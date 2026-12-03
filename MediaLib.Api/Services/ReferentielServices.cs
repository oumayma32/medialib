using MediaLib.Api.Data;
using MediaLib.Api.Models;
using MediaLib.Shared;
using Microsoft.EntityFrameworkCore;

namespace MediaLib.Api.Services;

public interface IAuteurService
{
    Task<IReadOnlyList<AuteurDto>> ListerAsync();
    Task<AuteurDto?> ObtenirAsync(int id);
    Task<Resultat<AuteurDto>> CreerAsync(AuteurEditDto dto);
    Task<Resultat<AuteurDto>> ModifierAsync(int id, AuteurEditDto dto);
    Task<Resultat<bool>> SupprimerAsync(int id);
}

public class AuteurService(AppDbContext db) : IAuteurService
{
    public async Task<IReadOnlyList<AuteurDto>> ListerAsync() =>
        await db.Auteurs.AsNoTracking().OrderBy(a => a.Nom).ThenBy(a => a.Prenom)
            .Select(a => new AuteurDto(a.Id, a.Nom, a.Prenom, a.Biographie, a.Livres.Count(), a.ImageRef)).ToListAsync();

    public Task<AuteurDto?> ObtenirAsync(int id) =>
        db.Auteurs.AsNoTracking().Where(a => a.Id == id)
            .Select(a => new AuteurDto(a.Id, a.Nom, a.Prenom, a.Biographie, a.Livres.Count(), a.ImageRef)).FirstOrDefaultAsync();

    public async Task<Resultat<AuteurDto>> CreerAsync(AuteurEditDto dto)
    {
        if (!await ValidationImages.ValiderAsync(db, dto.ImageRef, avatars: true, externe: true))
            return Resultat<AuteurDto>.Echec(ErreurType.Invalide, "Image invalide.");
        var a = new Auteur { Nom = dto.Nom.Trim(), Prenom = dto.Prenom.Trim(), Biographie = dto.Biographie, ImageRef = Vide(dto.ImageRef) };
        db.Auteurs.Add(a);
        await db.SaveChangesAsync();
        return Resultat<AuteurDto>.Ok(new AuteurDto(a.Id, a.Nom, a.Prenom, a.Biographie, 0, a.ImageRef));
    }

    public async Task<Resultat<AuteurDto>> ModifierAsync(int id, AuteurEditDto dto)
    {
        var a = await db.Auteurs.FirstOrDefaultAsync(x => x.Id == id);
        if (a is null) return Resultat<AuteurDto>.Echec(ErreurType.Introuvable, "Auteur introuvable.");
        if (!await ValidationImages.ValiderAsync(db, dto.ImageRef, avatars: true, externe: true))
            return Resultat<AuteurDto>.Echec(ErreurType.Invalide, "Image invalide.");
        a.Nom = dto.Nom.Trim(); a.Prenom = dto.Prenom.Trim(); a.Biographie = dto.Biographie; a.ImageRef = Vide(dto.ImageRef);
        await db.SaveChangesAsync();
        return Resultat<AuteurDto>.Ok((await ObtenirAsync(id))!);
    }

    public async Task<Resultat<bool>> SupprimerAsync(int id)
    {
        var a = await db.Auteurs.FirstOrDefaultAsync(x => x.Id == id);
        if (a is null) return Resultat<bool>.Echec(ErreurType.Introuvable, "Auteur introuvable.");
        if (await db.Livres.AnyAsync(l => l.AuteurId == id))
            return Resultat<bool>.Echec(ErreurType.Conflit, "Cet auteur est lié à au moins un livre : suppression impossible.");
        db.Auteurs.Remove(a);
        await db.SaveChangesAsync();
        return Resultat<bool>.Ok(true);
    }

    static string? Vide(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}

public interface ICategorieService
{
    Task<IReadOnlyList<CategorieDto>> ListerAsync();
    Task<CategorieDto?> ObtenirAsync(int id);
    Task<Resultat<CategorieDto>> CreerAsync(CategorieEditDto dto);
    Task<Resultat<CategorieDto>> ModifierAsync(int id, CategorieEditDto dto);
    Task<Resultat<bool>> SupprimerAsync(int id);
}

public class CategorieService(AppDbContext db) : ICategorieService
{
    public async Task<IReadOnlyList<CategorieDto>> ListerAsync() =>
        await db.Categories.AsNoTracking().OrderBy(c => c.Libelle)
            .Select(c => new CategorieDto(c.Id, c.Libelle, c.Livres.Count(), c.ImageRef)).ToListAsync();

    public Task<CategorieDto?> ObtenirAsync(int id) =>
        db.Categories.AsNoTracking().Where(c => c.Id == id)
            .Select(c => new CategorieDto(c.Id, c.Libelle, c.Livres.Count(), c.ImageRef)).FirstOrDefaultAsync();

    public async Task<Resultat<CategorieDto>> CreerAsync(CategorieEditDto dto)
    {
        var libelle = dto.Libelle.Trim();
        if (await db.Categories.AnyAsync(c => c.Libelle == libelle))
            return Resultat<CategorieDto>.Echec(ErreurType.Conflit, "Cette catégorie existe déjà.");
        if (!await ValidationImages.ValiderAsync(db, dto.ImageRef, avatars: true, externe: true))
            return Resultat<CategorieDto>.Echec(ErreurType.Invalide, "Image invalide.");
        var c = new Categorie { Libelle = libelle, ImageRef = string.IsNullOrWhiteSpace(dto.ImageRef) ? null : dto.ImageRef };
        db.Categories.Add(c);
        await db.SaveChangesAsync();
        return Resultat<CategorieDto>.Ok(new CategorieDto(c.Id, c.Libelle, 0, c.ImageRef));
    }

    public async Task<Resultat<CategorieDto>> ModifierAsync(int id, CategorieEditDto dto)
    {
        var c = await db.Categories.FirstOrDefaultAsync(x => x.Id == id);
        if (c is null) return Resultat<CategorieDto>.Echec(ErreurType.Introuvable, "Catégorie introuvable.");
        var libelle = dto.Libelle.Trim();
        if (await db.Categories.AnyAsync(x => x.Libelle == libelle && x.Id != id))
            return Resultat<CategorieDto>.Echec(ErreurType.Conflit, "Cette catégorie existe déjà.");
        if (!await ValidationImages.ValiderAsync(db, dto.ImageRef, avatars: true, externe: true))
            return Resultat<CategorieDto>.Echec(ErreurType.Invalide, "Image invalide.");
        c.Libelle = libelle;
        c.ImageRef = string.IsNullOrWhiteSpace(dto.ImageRef) ? null : dto.ImageRef;
        await db.SaveChangesAsync();
        return Resultat<CategorieDto>.Ok((await ObtenirAsync(id))!);
    }

    public async Task<Resultat<bool>> SupprimerAsync(int id)
    {
        var c = await db.Categories.FirstOrDefaultAsync(x => x.Id == id);
        if (c is null) return Resultat<bool>.Echec(ErreurType.Introuvable, "Catégorie introuvable.");
        if (await db.Livres.AnyAsync(l => l.CategorieId == id))
            return Resultat<bool>.Echec(ErreurType.Conflit, "Cette catégorie est liée à au moins un livre : suppression impossible.");
        db.Categories.Remove(c);
        await db.SaveChangesAsync();
        return Resultat<bool>.Ok(true);
    }
}
