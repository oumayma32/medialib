using MediaLib.Api.Data;
using MediaLib.Api.Models;
using MediaLib.Api.Services;
using MediaLib.Shared;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace MediaLib.Tests;

public sealed class Fixture : IDisposable
{
    readonly SqliteConnection _cx = new("DataSource=:memory:");
    public AppDbContext Db { get; }
    public FakeTimeProvider Temps { get; } = new(new DateTimeOffset(2026, 11, 20, 9, 0, 0, TimeSpan.Zero));
    public EmpruntService Service { get; }

    public Fixture()
    {
        _cx.Open();
        Db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_cx).Options);
        Db.Database.EnsureCreated();
        Db.Auteurs.Add(new Auteur { Id = 1, Nom = "Hugo", Prenom = "Victor" });
        Db.Categories.Add(new Categorie { Id = 1, Libelle = "Roman" });
        Db.Users.Add(new Utilisateur { Id = "u1", UserName = "u1@t.tn", Email = "u1@t.tn", Nom = "A", Prenom = "B" });
        Db.Users.Add(new Utilisateur { Id = "u2", UserName = "u2@t.tn", Email = "u2@t.tn", Nom = "C", Prenom = "D" });
        Db.SaveChanges();
        Service = new EmpruntService(Db, Temps);
    }

    public Livre AjouterLivre(int exemplaires = 3)
    {
        var n = Db.Livres.Count() + 1;
        var l = new Livre
        {
            Titre = $"Livre {n}", Isbn = IsbnHelper.CompleterIsbn13($"978{n:D9}"), AnneePublication = 2000,
            NombreExemplaires = exemplaires, NombreDisponibles = exemplaires, AuteurId = 1, CategorieId = 1,
        };
        Db.Livres.Add(l);
        Db.SaveChanges();
        return l;
    }

    public void Dispose() { Db.Dispose(); _cx.Dispose(); }
}

public class EmpruntServiceTests
{
    [Fact]
    public async Task Emprunt_dure_21_jours_et_decremente_le_stock()
    {
        using var f = new Fixture();
        var livre = f.AjouterLivre(2);

        var r = await f.Service.EmprunterAsync("u1", livre.Id);

        Assert.True(r.Succes);
        Assert.Equal(r.Valeur!.DateEmprunt.AddDays(21), r.Valeur.DateRetourPrevue);
        Assert.Equal(1, f.Db.Livres.AsNoTracking().First(l => l.Id == livre.Id).NombreDisponibles);
    }

    [Fact]
    public async Task Sixieme_emprunt_en_cours_est_refuse()
    {
        using var f = new Fixture();
        for (var i = 0; i < 5; i++)
            Assert.True((await f.Service.EmprunterAsync("u1", f.AjouterLivre().Id)).Succes);

        var sixieme = await f.Service.EmprunterAsync("u1", f.AjouterLivre().Id);

        Assert.Equal(ErreurType.Conflit, sixieme.Type);
    }

    [Fact]
    public async Task Livre_sans_exemplaire_disponible_est_refuse()
    {
        using var f = new Fixture();
        var livre = f.AjouterLivre(1);
        Assert.True((await f.Service.EmprunterAsync("u1", livre.Id)).Succes);

        var r = await f.Service.EmprunterAsync("u2", livre.Id);

        Assert.Equal(ErreurType.Conflit, r.Type);
    }

    [Fact]
    public async Task Meme_livre_deux_fois_par_le_meme_membre_est_refuse()
    {
        using var f = new Fixture();
        var livre = f.AjouterLivre(3);
        await f.Service.EmprunterAsync("u1", livre.Id);

        Assert.Equal(ErreurType.Conflit, (await f.Service.EmprunterAsync("u1", livre.Id)).Type);
    }

    [Fact]
    public async Task Retour_remet_l_exemplaire_en_stock_et_ne_peut_etre_fait_qu_une_fois()
    {
        using var f = new Fixture();
        var livre = f.AjouterLivre(1);
        var emprunt = (await f.Service.EmprunterAsync("u1", livre.Id)).Valeur!;

        Assert.True((await f.Service.RetournerAsync(emprunt.Id)).Succes);
        Assert.Equal(1, f.Db.Livres.AsNoTracking().First(l => l.Id == livre.Id).NombreDisponibles);
        Assert.Equal(ErreurType.Conflit, (await f.Service.RetournerAsync(emprunt.Id)).Type);
    }

    [Fact]
    public async Task Emprunt_depasse_apres_22_jours_apparait_en_retard()
    {
        using var f = new Fixture();
        await f.Service.EmprunterAsync("u1", f.AjouterLivre().Id);
        Assert.Empty(await f.Service.ListerAsync(enRetard: true, enCours: null));

        f.Temps.Advance(TimeSpan.FromDays(22));

        var retards = await f.Service.ListerAsync(enRetard: true, enCours: null);
        Assert.Single(retards);
        Assert.True(retards[0].EnRetard);
    }

    [Fact]
    public async Task Un_membre_ne_voit_pas_l_emprunt_d_un_autre_mais_le_personnel_oui()
    {
        using var f = new Fixture();
        var emprunt = (await f.Service.EmprunterAsync("u1", f.AjouterLivre().Id)).Valeur!;

        Assert.Equal(ErreurType.Introuvable, (await f.Service.ObtenirAsync(emprunt.Id, "u2", estGestionnaire: false)).Type);
        Assert.True((await f.Service.ObtenirAsync(emprunt.Id, "u1", estGestionnaire: false)).Succes);
        Assert.True((await f.Service.ObtenirAsync(emprunt.Id, "u2", estGestionnaire: true)).Succes);
    }
}
