using MediaLib.Api.Data;
using MediaLib.Api.Models;
using MediaLib.Shared;
using Microsoft.EntityFrameworkCore;

namespace MediaLib.Api.Services;

public interface IAvisService
{
    Task<IReadOnlyList<AvisDto>> ListerAsync(int livreId);
    Task<Resultat<AvisDto>> PublierAsync(string userId, int livreId, AvisCreateDto dto);
}

public class AvisService(AppDbContext db, TimeProvider time) : IAvisService
{
    public async Task<IReadOnlyList<AvisDto>> ListerAsync(int livreId) =>
        await db.Avis.AsNoTracking().Where(a => a.LivreId == livreId).OrderByDescending(a => a.Date)
            .Select(a => new AvisDto(a.Id, a.LivreId, a.Utilisateur.Prenom + " " + a.Utilisateur.Nom, a.Note, a.Commentaire, a.Date, a.Utilisateur.AvatarRef))
            .ToListAsync();

    public async Task<Resultat<AvisDto>> PublierAsync(string userId, int livreId, AvisCreateDto dto)
    {
        if (!await db.Livres.AnyAsync(l => l.Id == livreId))
            return Resultat<AvisDto>.Echec(ErreurType.Introuvable, "Livre introuvable.");
        if (!await db.Emprunts.AnyAsync(e => e.LivreId == livreId && e.UtilisateurId == userId))
            return Resultat<AvisDto>.Echec(ErreurType.Interdit, "Vous devez avoir emprunté ce livre pour le noter.");

        var avis = await db.Avis.FirstOrDefaultAsync(a => a.LivreId == livreId && a.UtilisateurId == userId);
        if (avis is null)
        {
            avis = new Avis { LivreId = livreId, UtilisateurId = userId };
            db.Avis.Add(avis);
        }
        avis.Note = dto.Note;
        avis.Commentaire = dto.Commentaire;
        avis.Date = time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync();

        var res = await db.Avis.AsNoTracking().Where(a => a.Id == avis.Id)
            .Select(a => new AvisDto(a.Id, a.LivreId, a.Utilisateur.Prenom + " " + a.Utilisateur.Nom, a.Note, a.Commentaire, a.Date, a.Utilisateur.AvatarRef))
            .FirstAsync();
        return Resultat<AvisDto>.Ok(res);
    }
}

public interface IStatsService { Task<StatsDto> CalculerAsync(); }

public class StatsService(AppDbContext db, TimeProvider time) : IStatsService
{
    static readonly string[] Mois = ["janv.", "févr.", "mars", "avr.", "mai", "juin", "juil.", "août", "sept.", "oct.", "nov.", "déc."];

    public async Task<StatsDto> CalculerAsync()
    {
        var now = time.GetUtcNow().UtcDateTime;

        var totalLivres = await db.Livres.CountAsync();
        var totalExemplaires = await db.Livres.SumAsync(l => (int?)l.NombreExemplaires) ?? 0;
        var membres = await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id
                             where r.Name == Roles.Membre select ur.UserId).CountAsync();
        var enCours = await db.Emprunts.CountAsync(e => e.DateRetourEffective == null);
        var enRetard = await db.Emprunts.CountAsync(e => e.DateRetourEffective == null && e.DateRetourPrevue < now);

        var top = await db.Emprunts.GroupBy(e => e.Livre.Titre)
            .Select(g => new { Titre = g.Key, N = g.Count() })
            .OrderByDescending(x => x.N).ThenBy(x => x.Titre).Take(5).ToListAsync();

        var debut = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-5);
        var dates = await db.Emprunts.Where(e => e.DateEmprunt >= debut).Select(e => e.DateEmprunt).ToListAsync();
        var parMois = Enumerable.Range(0, 6).Select(i =>
        {
            var m = debut.AddMonths(i);
            return new StatItem($"{Mois[m.Month - 1]} {m.Year % 100:00}", dates.Count(d => d.Year == m.Year && d.Month == m.Month));
        }).ToList();

        var parCategorie = await db.Categories.OrderBy(c => c.Libelle)
            .Select(c => new { c.Libelle, N = c.Livres.Count() }).ToListAsync();

        return new StatsDto(totalLivres, totalExemplaires, membres, enCours, enRetard,
            top.Select(t => new StatItem(t.Titre, t.N)).ToList(), parMois,
            parCategorie.Select(c => new StatItem(c.Libelle, c.N)).ToList());
    }
}
