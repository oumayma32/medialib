using MediaLib.Api.Data;
using MediaLib.Api.Models;
using MediaLib.Api.Notifications;
using MediaLib.Shared;
using Microsoft.EntityFrameworkCore;

namespace MediaLib.Api.Services;

public interface IEmpruntService
{
    Task<Resultat<EmpruntDto>> EmprunterAsync(string userId, int livreId);
    Task<Resultat<EmpruntDto>> RetournerAsync(int empruntId);
    Task<IReadOnlyList<EmpruntDto>> MesEmpruntsAsync(string userId);
    Task<Resultat<EmpruntDto>> ObtenirAsync(int id, string userId, bool estGestionnaire);
    Task<IReadOnlyList<EmpruntDto>> ListerAsync(bool? enRetard, bool? enCours, DateTime? du = null, DateTime? au = null);
}

public class EmpruntService(AppDbContext db, TimeProvider time, INotificationService? notifications = null, TarifsOptions? tarifs = null) : IEmpruntService
{
    readonly int _tarifJour = tarifs?.PenaliteParJourMillimes ?? 200;

    static IQueryable<EmpruntDto> Projeter(IQueryable<Emprunt> q, DateTime maintenant) =>
        q.Select(e => new EmpruntDto(
            e.Id, e.LivreId, e.Livre.Titre, e.UtilisateurId, e.Utilisateur.Prenom + " " + e.Utilisateur.Nom,
            e.DateEmprunt, e.DateRetourPrevue, e.DateRetourEffective,
            e.DateRetourEffective == null && e.DateRetourPrevue < maintenant,
            e.PrixMillimes, e.PenaliteMillimes ?? 0, e.Livre.CouvertureUrl));

    int Penalite(DateTime prevue, DateTime fin)
    {
        var jours = (int)Math.Ceiling((fin - prevue).TotalDays);
        return jours <= 0 ? 0 : jours * _tarifJour;
    }

    IReadOnlyList<EmpruntDto> Completer(IEnumerable<EmpruntDto> liste, DateTime maintenant) =>
        liste.Select(d => d.DateRetourEffective is null && d.EnRetard ? d with { PenaliteMillimes = Penalite(d.DateRetourPrevue, maintenant) } : d).ToList();

    public async Task<Resultat<EmpruntDto>> EmprunterAsync(string userId, int livreId)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var livre = await db.Livres.FirstOrDefaultAsync(l => l.Id == livreId);
        if (livre is null) return Resultat<EmpruntDto>.Echec(ErreurType.Introuvable, "Livre introuvable.");

        var enCours = db.Emprunts.Where(e => e.UtilisateurId == userId && e.DateRetourEffective == null);
        if (await enCours.CountAsync() >= Regles.MaxEmpruntsEnCours)
            return Resultat<EmpruntDto>.Echec(ErreurType.Conflit, $"Vous avez déjà {Regles.MaxEmpruntsEnCours} emprunts en cours.");
        if (await enCours.AnyAsync(e => e.LivreId == livreId))
            return Resultat<EmpruntDto>.Echec(ErreurType.Conflit, "Vous avez déjà emprunté ce livre.");
        if (livre.NombreDisponibles <= 0)
            return Resultat<EmpruntDto>.Echec(ErreurType.Conflit, "Aucun exemplaire disponible.");

        livre.NombreDisponibles--;
        var emprunt = new Emprunt
        {
            LivreId = livreId, UtilisateurId = userId, PrixMillimes = livre.PrixMillimes,
            DateEmprunt = now, DateRetourPrevue = now.AddDays(Regles.DureeEmpruntJours),
        };
        db.Emprunts.Add(emprunt);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException)
        {
            return Resultat<EmpruntDto>.Echec(ErreurType.Conflit, "Le stock vient de changer, veuillez réessayer.");
        }

        if (notifications is not null) await notifications.EmpruntConfirmeAsync(emprunt.Id);
        return Resultat<EmpruntDto>.Ok(await Projeter(db.Emprunts.AsNoTracking().Where(e => e.Id == emprunt.Id), now).FirstAsync());
    }

    public async Task<Resultat<EmpruntDto>> RetournerAsync(int empruntId)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var emprunt = await db.Emprunts.Include(e => e.Livre).FirstOrDefaultAsync(e => e.Id == empruntId);
        if (emprunt is null) return Resultat<EmpruntDto>.Echec(ErreurType.Introuvable, "Emprunt introuvable.");
        if (emprunt.DateRetourEffective is not null)
            return Resultat<EmpruntDto>.Echec(ErreurType.Conflit, "Ce retour a déjà été enregistré.");

        emprunt.DateRetourEffective = now;
        emprunt.PenaliteMillimes = Penalite(emprunt.DateRetourPrevue, now);
        emprunt.Livre.NombreDisponibles++;
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException)
        {
            return Resultat<EmpruntDto>.Echec(ErreurType.Conflit, "Le stock vient de changer, veuillez réessayer.");
        }

        if (notifications is not null) await notifications.RetourEnregistreAsync(empruntId);
        return Resultat<EmpruntDto>.Ok(await Projeter(db.Emprunts.AsNoTracking().Where(e => e.Id == empruntId), now).FirstAsync());
    }

    public async Task<IReadOnlyList<EmpruntDto>> MesEmpruntsAsync(string userId)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var liste = await Projeter(db.Emprunts.AsNoTracking().Where(e => e.UtilisateurId == userId)
            .OrderBy(e => e.DateRetourEffective != null).ThenByDescending(e => e.DateEmprunt), now).ToListAsync();
        return Completer(liste, now);
    }

    public async Task<Resultat<EmpruntDto>> ObtenirAsync(int id, string userId, bool estGestionnaire)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var e = await Projeter(db.Emprunts.AsNoTracking().Where(x => x.Id == id), now).FirstOrDefaultAsync();
        if (e is null || (!estGestionnaire && e.UtilisateurId != userId))
            return Resultat<EmpruntDto>.Echec(ErreurType.Introuvable, "Emprunt introuvable.");
        return Resultat<EmpruntDto>.Ok(Completer([e], now)[0]);
    }

    public async Task<IReadOnlyList<EmpruntDto>> ListerAsync(bool? enRetard, bool? enCours, DateTime? du = null, DateTime? au = null)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var q = db.Emprunts.AsNoTracking().AsQueryable();
        if (enRetard == true) q = q.Where(e => e.DateRetourEffective == null && e.DateRetourPrevue < now);
        if (enCours == true) q = q.Where(e => e.DateRetourEffective == null);
        if (du is DateTime debut) q = q.Where(e => e.DateEmprunt >= debut);
        if (au is DateTime fin) q = q.Where(e => e.DateEmprunt < fin);
        var liste = await Projeter(q.OrderByDescending(e => e.DateEmprunt).Take(500), now).ToListAsync();
        return Completer(liste, now);
    }
}
