using System.Linq.Expressions;
using MediaLib.Api.Data;
using MediaLib.Api.Models;
using MediaLib.Shared;
using Microsoft.EntityFrameworkCore;

namespace MediaLib.Api.Services;

public interface ILivreService
{
    Task<PagedResult<LivreDto>> RechercherAsync(LivreFiltre filtre);
    Task<IReadOnlyList<LivreDto>> ChercherAsync(string texte, int n);
    Task<LivreDto?> ObtenirAsync(int id);
    Task<Resultat<LivreDto>> CreerAsync(LivreEditDto dto);
    Task<Resultat<LivreDto>> ModifierAsync(int id, LivreEditDto dto);
    Task<Resultat<bool>> SupprimerAsync(int id);
    Task<IReadOnlyList<LivreDto>> DerniersAjoutsAsync(int n);
    Task<IReadOnlyList<LivreDto>> PopulairesAsync(int n);
    Task<IReadOnlyList<LivreDto>> StockCritiqueAsync(int n);
    Task<IReadOnlyList<LivreDto>> SimilairesAsync(int id, int n);
    Task<IReadOnlyList<LivreDto>> RecommandationsAsync(string userId, int n);
}

public class LivreService(AppDbContext db) : ILivreService
{
    static readonly Expression<Func<Livre, LivreDto>> ToDto = l => new LivreDto(
        l.Id, l.Titre, l.Isbn, l.Resume, l.AnneePublication, l.NombreExemplaires, l.NombreDisponibles,
        l.CouvertureUrl, l.AuteurId, l.Auteur.Prenom + " " + l.Auteur.Nom, l.CategorieId, l.Categorie.Libelle,
        l.Avis.Average(a => (double?)a.Note), l.Avis.Count(), l.DateAjout, l.PrixMillimes);

    sealed record Candidat(int Id, string TitreNorm, string AuteurNorm);

    async Task<List<int>> IdsPertinentsAsync(IQueryable<Livre> source, string recherche)
    {
        var tokens = Recherche.Tokens(recherche);
        if (tokens.Count == 0) return [];

        var et = source;
        foreach (var t in tokens)
        {
            var tk = t;
            et = et.Where(l => l.TitreNorm.Contains(tk) || l.Auteur.NomNorm.Contains(tk) || l.Categorie.LibelleNorm.Contains(tk));
        }
        var exacts = await et.Select(l => new Candidat(l.Id, l.TitreNorm, l.Auteur.NomNorm)).Take(300).ToListAsync();
        if (exacts.Count > 0)
            return exacts
                .Select(c => (c.Id, S: Recherche.Score(tokens, c.TitreNorm, c.AuteurNorm)))
                .OrderByDescending(x => x.S.Score).ThenBy(x => x.Id).Select(x => x.Id).ToList();

        var tous = await source.Select(l => new Candidat(l.Id, l.TitreNorm, l.Auteur.NomNorm)).Take(3000).ToListAsync();
        return tous
            .Select(c => (c.Id, S: Recherche.Score(tokens, c.TitreNorm, c.AuteurNorm)))
            .Where(x => x.S.Score > 0 && x.S.Trouves * 2 >= tokens.Count)
            .OrderByDescending(x => x.S.Score).ThenBy(x => x.Id).Take(50).Select(x => x.Id).ToList();
    }

    public async Task<PagedResult<LivreDto>> RechercherAsync(LivreFiltre f)
    {
        var page = Math.Max(1, f.Page);
        var taille = Math.Clamp(f.PageSize, 1, 50);

        var q = db.Livres.AsNoTracking().AsQueryable();
        if (f.CategorieId is int cat) q = q.Where(l => l.CategorieId == cat);

        List<int>? ids = null;
        if (!string.IsNullOrWhiteSpace(f.Recherche))
        {
            ids = await IdsPertinentsAsync(q, f.Recherche);
            q = q.Where(l => ids.Contains(l.Id));
        }

        var total = ids?.Count ?? await q.CountAsync();

        if (ids is not null && string.Equals(f.Tri, "pertinence", StringComparison.OrdinalIgnoreCase))
        {
            var pageIds = ids.Skip((page - 1) * taille).Take(taille).ToList();
            var trouves = await q.Where(l => pageIds.Contains(l.Id)).Select(ToDto).ToListAsync();
            return new PagedResult<LivreDto>(trouves.OrderBy(l => pageIds.IndexOf(l.Id)).ToList(), page, taille, total);
        }

        IOrderedQueryable<Livre> trie = (f.Tri?.ToLowerInvariant(), f.Desc) switch
        {
            ("annee", false) => q.OrderBy(l => l.AnneePublication),
            ("annee", true) => q.OrderByDescending(l => l.AnneePublication),
            ("note", false) => q.OrderBy(l => l.Avis.Average(a => (double?)a.Note)),
            ("note", true) => q.OrderByDescending(l => l.Avis.Average(a => (double?)a.Note)),
            ("recent", _) => q.OrderByDescending(l => l.DateAjout),
            (_, true) => q.OrderByDescending(l => l.Titre),
            _ => q.OrderBy(l => l.Titre),
        };
        trie = trie.ThenBy(l => l.Id);

        var items = await trie.Skip((page - 1) * taille).Take(taille).Select(ToDto).ToListAsync();
        return new PagedResult<LivreDto>(items, page, taille, total);
    }

    public async Task<IReadOnlyList<LivreDto>> ChercherAsync(string texte, int n)
    {
        var ids = await IdsPertinentsAsync(db.Livres.AsNoTracking(), texte);
        var top = ids.Take(Math.Clamp(n, 1, 20)).ToList();
        var trouves = await db.Livres.AsNoTracking().Where(l => top.Contains(l.Id)).Select(ToDto).ToListAsync();
        return trouves.OrderBy(l => top.IndexOf(l.Id)).ToList();
    }

    public Task<LivreDto?> ObtenirAsync(int id) =>
        db.Livres.AsNoTracking().Where(l => l.Id == id).Select(ToDto).FirstOrDefaultAsync();

    public async Task<Resultat<LivreDto>> CreerAsync(LivreEditDto dto)
    {
        var isbn = IsbnHelper.Normaliser(dto.Isbn);
        if (!IsbnHelper.EstValide(isbn)) return Resultat<LivreDto>.Echec(ErreurType.Invalide, "ISBN invalide.");
        if (!await db.Auteurs.AnyAsync(a => a.Id == dto.AuteurId)) return Resultat<LivreDto>.Echec(ErreurType.Invalide, "Auteur inexistant.");
        if (!await db.Categories.AnyAsync(c => c.Id == dto.CategorieId)) return Resultat<LivreDto>.Echec(ErreurType.Invalide, "Catégorie inexistante.");
        if (!await ValidationImages.ValiderAsync(db, dto.CouvertureUrl, avatars: false, externe: true))
            return Resultat<LivreDto>.Echec(ErreurType.Invalide, "Image de couverture invalide.");
        if (await db.Livres.AnyAsync(l => l.Isbn == isbn)) return Resultat<LivreDto>.Echec(ErreurType.Conflit, "Cet ISBN existe déjà.");

        var livre = new Livre
        {
            Titre = dto.Titre.Trim(), Isbn = isbn, Resume = dto.Resume, AnneePublication = dto.AnneePublication,
            NombreExemplaires = dto.NombreExemplaires, NombreDisponibles = dto.NombreExemplaires, PrixMillimes = dto.PrixMillimes,
            CouvertureUrl = string.IsNullOrWhiteSpace(dto.CouvertureUrl) ? null : dto.CouvertureUrl,
            AuteurId = dto.AuteurId, CategorieId = dto.CategorieId, DateAjout = DateTime.UtcNow,
        };
        db.Livres.Add(livre);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { return Resultat<LivreDto>.Echec(ErreurType.Conflit, "Cet ISBN existe déjà."); }
        return Resultat<LivreDto>.Ok((await ObtenirAsync(livre.Id))!);
    }

    public async Task<Resultat<LivreDto>> ModifierAsync(int id, LivreEditDto dto)
    {
        var livre = await db.Livres.FirstOrDefaultAsync(l => l.Id == id);
        if (livre is null) return Resultat<LivreDto>.Echec(ErreurType.Introuvable, "Livre introuvable.");

        var isbn = IsbnHelper.Normaliser(dto.Isbn);
        if (!IsbnHelper.EstValide(isbn)) return Resultat<LivreDto>.Echec(ErreurType.Invalide, "ISBN invalide.");
        if (!await db.Auteurs.AnyAsync(a => a.Id == dto.AuteurId)) return Resultat<LivreDto>.Echec(ErreurType.Invalide, "Auteur inexistant.");
        if (!await db.Categories.AnyAsync(c => c.Id == dto.CategorieId)) return Resultat<LivreDto>.Echec(ErreurType.Invalide, "Catégorie inexistante.");
        if (!await ValidationImages.ValiderAsync(db, dto.CouvertureUrl, avatars: false, externe: true))
            return Resultat<LivreDto>.Echec(ErreurType.Invalide, "Image de couverture invalide.");
        if (await db.Livres.AnyAsync(l => l.Isbn == isbn && l.Id != id)) return Resultat<LivreDto>.Echec(ErreurType.Conflit, "Cet ISBN existe déjà.");

        var nouveauDispo = livre.NombreDisponibles + (dto.NombreExemplaires - livre.NombreExemplaires);
        if (nouveauDispo < 0)
            return Resultat<LivreDto>.Echec(ErreurType.Invalide, "Impossible de descendre sous le nombre d'exemplaires actuellement empruntés.");

        livre.Titre = dto.Titre.Trim(); livre.Isbn = isbn; livre.Resume = dto.Resume;
        livre.AnneePublication = dto.AnneePublication; livre.NombreExemplaires = dto.NombreExemplaires;
        livre.NombreDisponibles = nouveauDispo;
        livre.PrixMillimes = dto.PrixMillimes;
        livre.CouvertureUrl = string.IsNullOrWhiteSpace(dto.CouvertureUrl) ? null : dto.CouvertureUrl;
        livre.AuteurId = dto.AuteurId; livre.CategorieId = dto.CategorieId;

        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Resultat<LivreDto>.Echec(ErreurType.Conflit, "Le livre a été modifié entre-temps, rechargez la page."); }
        return Resultat<LivreDto>.Ok((await ObtenirAsync(id))!);
    }

    public async Task<Resultat<bool>> SupprimerAsync(int id)
    {
        var livre = await db.Livres.FirstOrDefaultAsync(l => l.Id == id);
        if (livre is null) return Resultat<bool>.Echec(ErreurType.Introuvable, "Livre introuvable.");
        if (await db.Emprunts.AnyAsync(e => e.LivreId == id))
            return Resultat<bool>.Echec(ErreurType.Conflit, "Ce livre possède un historique d'emprunts : suppression impossible.");
        db.Livres.Remove(livre);
        await db.SaveChangesAsync();
        return Resultat<bool>.Ok(true);
    }

    public async Task<IReadOnlyList<LivreDto>> DerniersAjoutsAsync(int n) =>
        await db.Livres.AsNoTracking().OrderByDescending(l => l.DateAjout).ThenByDescending(l => l.Id)
            .Take(Math.Clamp(n, 1, 24)).Select(ToDto).ToListAsync();

    public async Task<IReadOnlyList<LivreDto>> PopulairesAsync(int n) =>
        await db.Livres.AsNoTracking()
            .OrderByDescending(l => l.Emprunts.Count())
            .ThenByDescending(l => l.Avis.Average(a => (double?)a.Note))
            .ThenBy(l => l.Id)
            .Take(Math.Clamp(n, 1, 24)).Select(ToDto).ToListAsync();

    public async Task<IReadOnlyList<LivreDto>> StockCritiqueAsync(int n) =>
        await db.Livres.AsNoTracking().Where(l => l.NombreDisponibles <= 1)
            .OrderBy(l => l.NombreDisponibles).ThenByDescending(l => l.Emprunts.Count()).ThenBy(l => l.Id)
            .Take(Math.Clamp(n, 1, 30)).Select(ToDto).ToListAsync();

    public async Task<IReadOnlyList<LivreDto>> SimilairesAsync(int id, int n)
    {
        var src = await db.Livres.AsNoTracking().Where(l => l.Id == id)
            .Select(l => new { l.AuteurId, l.CategorieId }).FirstOrDefaultAsync();
        if (src is null) return [];
        return await db.Livres.AsNoTracking()
            .Where(l => l.Id != id && (l.AuteurId == src.AuteurId || l.CategorieId == src.CategorieId))
            .OrderByDescending(l => l.AuteurId == src.AuteurId)
            .ThenByDescending(l => l.Avis.Average(a => (double?)a.Note))
            .Take(Math.Clamp(n, 1, 12)).Select(ToDto).ToListAsync();
    }

    public async Task<IReadOnlyList<LivreDto>> RecommandationsAsync(string userId, int n)
    {
        var categories = await db.Emprunts.Where(e => e.UtilisateurId == userId)
            .GroupBy(e => e.Livre.CategorieId).OrderByDescending(g => g.Count())
            .Select(g => g.Key).Take(3).ToListAsync();
        var dejaLus = await db.Emprunts.Where(e => e.UtilisateurId == userId).Select(e => e.LivreId).Distinct().ToListAsync();

        var q = db.Livres.AsNoTracking().Where(l => !dejaLus.Contains(l.Id) && l.NombreDisponibles > 0);
        if (categories.Count > 0) q = q.Where(l => categories.Contains(l.CategorieId));

        return await q.OrderByDescending(l => l.Avis.Average(a => (double?)a.Note))
            .ThenByDescending(l => l.DateAjout)
            .Take(Math.Clamp(n, 1, 12)).Select(ToDto).ToListAsync();
    }
}
