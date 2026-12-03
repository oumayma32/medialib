using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MediaLib.Api.Data;
using MediaLib.Api.Models;
using MediaLib.Api.Services;
using MediaLib.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MediaLib.Api.Notifications;

public sealed record Personnel(string Id, string Prenom, string Telephone);

public interface INotificationService
{
    Task EmpruntConfirmeAsync(int empruntId);
    Task RetourEnregistreAsync(int empruntId);
    Task AlerteSecuriteAsync(string utilisateurId, string detail);
    Task ConfirmerActivationAsync(string utilisateurId);
    Task<Resultat<string>> EnvoyerTestAsync(string utilisateurId);
    Task<bool> AjouterAsync(string? utilisateurId, string destinataire, string type, MessagePret message, string cle, bool proactive, DateTime? planifieeLe = null);
    Task<IReadOnlyList<Personnel>> PersonnelAsync(bool adminSeulement);
    Task<IReadOnlyList<NotificationDto>> ListerAsync(string? utilisateurId, int max);
    DateTime VersLocal(DateTime utc);
}

public class NotificationService(AppDbContext db, TimeProvider time, IOptions<NotificationsOptions> options,
    ILogger<NotificationService> log) : INotificationService
{
    public DateTime VersLocal(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Fuseau.Obtenir(options.Value.FuseauHoraire));

    public async Task EmpruntConfirmeAsync(int empruntId)
    {
        try
        {
            var e = await db.Emprunts.AsNoTracking().Where(x => x.Id == empruntId).Select(x => new
            {
                x.Id, x.UtilisateurId, x.PrixMillimes, x.DateRetourPrevue, Titre = x.Livre.Titre,
                Prenom = x.Utilisateur.Prenom, x.Utilisateur.Telephone, x.Utilisateur.WhatsAppActif,
            }).FirstOrDefaultAsync();
            if (e is null || !e.WhatsAppActif || string.IsNullOrEmpty(e.Telephone)) return;
            var message = ModelesMessages.ConfirmationEmprunt(e.Prenom, e.Titre, e.PrixMillimes, VersLocal(e.DateRetourPrevue));
            await AjouterAsync(e.UtilisateurId, e.Telephone, "emprunt", message, $"emprunt:{e.Id}", false);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Notification d'emprunt non planifiée (emprunt {Id}).", empruntId);
        }
    }

    public async Task RetourEnregistreAsync(int empruntId)
    {
        try
        {
            var e = await db.Emprunts.AsNoTracking().Where(x => x.Id == empruntId).Select(x => new
            {
                x.Id, x.UtilisateurId, Penalite = x.PenaliteMillimes ?? 0, Titre = x.Livre.Titre,
                Prenom = x.Utilisateur.Prenom, x.Utilisateur.Telephone, x.Utilisateur.WhatsAppActif,
            }).FirstOrDefaultAsync();
            if (e is null || !e.WhatsAppActif || string.IsNullOrEmpty(e.Telephone)) return;
            await AjouterAsync(e.UtilisateurId, e.Telephone, "retour", ModelesMessages.ConfirmationRetour(e.Prenom, e.Titre, e.Penalite), $"retour:{e.Id}", false);

            if (e.Penalite > 0)
            {
                var nom = await db.Users.AsNoTracking().Where(u => u.Id == e.UtilisateurId).Select(u => u.Prenom + " " + u.Nom).FirstAsync();
                foreach (var p in await PersonnelAsync(false))
                    await AjouterAsync(p.Id, p.Telephone, "alerte", ModelesMessages.AlertePersonnel(
                        $"{nom} a rendu « {e.Titre} » avec {Argent.Format(e.Penalite)} de pénalité à encaisser"), $"penalite:{e.Id}:{p.Id}", false);
            }
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Notification de retour non planifiée (emprunt {Id}).", empruntId);
        }
    }

    public async Task AlerteSecuriteAsync(string utilisateurId, string detail)
    {
        try
        {
            var maintenant = time.GetUtcNow().UtcDateTime;
            foreach (var admin in await PersonnelAsync(true))
                await AjouterAsync(admin.Id, admin.Telephone, "securite", ModelesMessages.AlertePersonnel(detail),
                    $"secu:{utilisateurId}:{admin.Id}:{maintenant:yyyyMMddHH}", false);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Alerte de sécurité non planifiée.");
        }
    }

    public async Task ConfirmerActivationAsync(string utilisateurId)
    {
        var u = await db.Users.AsNoTracking().Where(x => x.Id == utilisateurId).Select(x => new { x.Prenom, x.Telephone, x.WhatsAppActif }).FirstOrDefaultAsync();
        if (u is null || !u.WhatsAppActif || string.IsNullOrEmpty(u.Telephone)) return;
        var empreinte = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(u.Telephone)))[..8];
        await AjouterAsync(utilisateurId, u.Telephone, "activation", ModelesMessages.MessageTest(u.Prenom), $"activation:{utilisateurId}:{empreinte}", false);
    }

    public async Task<Resultat<string>> EnvoyerTestAsync(string utilisateurId)
    {
        var u = await db.Users.AsNoTracking().Where(x => x.Id == utilisateurId).Select(x => new { x.Prenom, x.Telephone, x.WhatsAppActif }).FirstOrDefaultAsync();
        if (u is null) return Resultat<string>.Echec(ErreurType.Introuvable, "Utilisateur introuvable.");
        if (!u.WhatsAppActif || string.IsNullOrEmpty(u.Telephone))
            return Resultat<string>.Echec(ErreurType.Invalide, "Activez WhatsApp et renseignez un numéro valide dans votre profil.");
        await AjouterAsync(utilisateurId, u.Telephone, "test", ModelesMessages.MessageTest(u.Prenom), $"test:{utilisateurId}:{Guid.NewGuid():N}", false);
        return Resultat<string>.Ok($"Message de test planifié vers {Telephone.Masquer(u.Telephone)}.");
    }

    public async Task<bool> AjouterAsync(string? utilisateurId, string destinataire, string type, MessagePret message, string cle, bool proactive, DateTime? planifieeLe = null)
    {
        if (await db.Notifications.AnyAsync(n => n.Cle == cle)) return false;
        var n = new Notification
        {
            UtilisateurId = utilisateurId, Destinataire = destinataire, Type = type, Modele = message.Modele,
            ParametresJson = JsonSerializer.Serialize(message.Parametres), Contenu = message.Texte,
            Statut = StatutNotification.Planifiee, Cle = cle, Proactive = proactive,
            PlanifieeLe = planifieeLe ?? time.GetUtcNow().UtcDateTime,
        };
        db.Notifications.Add(n);
        try
        {
            await db.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateException)
        {
            db.Entry(n).State = EntityState.Detached;
            return false;
        }
    }

    public async Task<IReadOnlyList<Personnel>> PersonnelAsync(bool adminSeulement)
    {
        var roles = adminSeulement ? new[] { Roles.Admin } : new[] { Roles.Bibliothecaire, Roles.Admin };
        var liste = await (from ur in db.UserRoles
                           join r in db.Roles on ur.RoleId equals r.Id
                           join u in db.Users on ur.UserId equals u.Id
                           where roles.Contains(r.Name!) && u.WhatsAppActif && u.Telephone != null
                           select new { u.Id, u.Prenom, Telephone = u.Telephone! }).Distinct().ToListAsync();
        return liste.Select(x => new Personnel(x.Id, x.Prenom, x.Telephone)).ToList();
    }

    public async Task<IReadOnlyList<NotificationDto>> ListerAsync(string? utilisateurId, int max)
    {
        var q = db.Notifications.AsNoTracking().AsQueryable();
        if (utilisateurId is not null) q = q.Where(n => n.UtilisateurId == utilisateurId);
        var liste = await q.OrderByDescending(n => n.Id).Take(Math.Clamp(max, 1, 200)).ToListAsync();
        return liste.Select(n => new NotificationDto(n.Id, n.Type, Telephone.Masquer(n.Destinataire), n.Contenu, n.Statut.ToString(),
            n.PlanifieeLe, n.EnvoyeeLe, n.Erreur, n.Tentatives)).ToList();
    }
}

public static class Fuseau
{
    public static TimeZoneInfo Obtenir(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return id == "Africa/Tunis"
                ? TimeZoneInfo.CreateCustomTimeZone("Tunis", TimeSpan.FromHours(1), "Tunis", "Tunis")
                : TimeZoneInfo.Utc;
        }
    }
}
