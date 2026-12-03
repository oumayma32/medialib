using MediaLib.Api.Data;
using MediaLib.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MediaLib.Api.Notifications;

public sealed record Planifie(string? UtilisateurId, string Destinataire, string Type, MessagePret Message, string Cle);

public class PlanificateurNotifications(AppDbContext db, INotificationService notifications,
    IOptions<NotificationsOptions> options, IOptions<TarifsOptions> tarifs)
{
    public async Task<IReadOnlyList<Planifie>> CalculerAsync(DateTime maintenantUtc)
    {
        var o = options.Value;
        var tarif = tarifs.Value.PenaliteParJourMillimes;
        var localMaintenant = notifications.VersLocal(maintenantUtc);
        var aujourdhui = localMaintenant.Date;
        var plan = new List<Planifie>();

        var ouverts = await db.Emprunts.AsNoTracking()
            .Where(e => e.DateRetourEffective == null && e.Utilisateur.WhatsAppActif && e.Utilisateur.Telephone != null)
            .Select(e => new { e.Id, e.UtilisateurId, e.Utilisateur.Prenom, Tel = e.Utilisateur.Telephone!, Titre = e.Livre.Titre, e.DateRetourPrevue })
            .ToListAsync();

        foreach (var e in ouverts)
        {
            var echeance = notifications.VersLocal(e.DateRetourPrevue).Date;
            var delta = (echeance - aujourdhui).Days;
            if (delta is >= 2 and <= 3)
                plan.Add(new(e.UtilisateurId, e.Tel, "rappel", ModelesMessages.RappelRetour(e.Prenom, e.Titre, echeance, delta, tarif), $"rappel3:{e.Id}"));
            else if (delta == 1)
                plan.Add(new(e.UtilisateurId, e.Tel, "rappel", ModelesMessages.RappelRetour(e.Prenom, e.Titre, echeance, delta, tarif), $"rappel1:{e.Id}"));
            else if (delta == 0)
                plan.Add(new(e.UtilisateurId, e.Tel, "rappel", ModelesMessages.RappelRetour(e.Prenom, e.Titre, echeance, 0, tarif), $"echeance:{e.Id}"));
            else if (delta < 0)
            {
                var jours = -delta;
                var palier = (jours - 1) / 7;
                plan.Add(new(e.UtilisateurId, e.Tel, "retard", ModelesMessages.AlerteRetard(e.Prenom, e.Titre, echeance, jours, jours * tarif), $"retard:{e.Id}:{palier}"));
            }
        }

        var personnel = await notifications.PersonnelAsync(false);
        if (personnel.Count > 0)
        {
            var echeances = await db.Emprunts.AsNoTracking().Where(e => e.DateRetourEffective == null).Select(e => e.DateRetourPrevue).ToListAsync();
            var locales = echeances.Select(d => notifications.VersLocal(d).Date).ToList();
            var aRendre = locales.Count(d => d == aujourdhui);
            var enRetard = locales.Count(d => d < aujourdhui);
            var indisponibles = await db.Livres.CountAsync(l => l.NombreDisponibles == 0);

            if (localMaintenant.Hour >= o.HeureBriefing && aRendre + enRetard + indisponibles > 0)
            {
                var resume = $"{aRendre} livre(s) à rendre aujourd'hui, {enRetard} emprunt(s) en retard, {indisponibles} titre(s) sans exemplaire disponible";
                foreach (var p in personnel)
                    plan.Add(new(p.Id, p.Telephone, "briefing", ModelesMessages.PointDuJour(p.Prenom, aujourdhui, resume), $"briefing:{p.Id}:{aujourdhui:yyyy-MM-dd}"));
            }

            var limite = maintenantUtc.AddDays(-o.PerteJours);
            var perdus = await db.Emprunts.AsNoTracking()
                .Where(e => e.DateRetourEffective == null && e.DateRetourPrevue < limite)
                .Select(e => new { e.Id, Titre = e.Livre.Titre, Prenom = e.Utilisateur.Prenom, Nom = e.Utilisateur.Nom, e.DateRetourPrevue })
                .ToListAsync();
            foreach (var perdu in perdus)
            {
                var jours = (int)(maintenantUtc - perdu.DateRetourPrevue).TotalDays;
                var detail = $"« {perdu.Titre} » emprunté par {perdu.Prenom} {perdu.Nom} est en retard de {jours} jours : vérifier la situation (perte possible)";
                foreach (var p in personnel)
                    plan.Add(new(p.Id, p.Telephone, "alerte", ModelesMessages.AlertePersonnel(detail), $"perte:{perdu.Id}:{p.Id}"));
            }
        }

        var cles = plan.Select(p => p.Cle).ToList();
        var existantes = (await db.Notifications.AsNoTracking().Where(n => cles.Contains(n.Cle)).Select(n => n.Cle).ToListAsync()).ToHashSet();
        return plan.Where(p => !existantes.Contains(p.Cle)).ToList();
    }

    public async Task<int> PlanifierAsync(DateTime maintenantUtc)
    {
        var nombre = 0;
        foreach (var p in await CalculerAsync(maintenantUtc))
            if (await notifications.AjouterAsync(p.UtilisateurId, p.Destinataire, p.Type, p.Message, p.Cle, proactive: true)) nombre++;
        return nombre;
    }
}
