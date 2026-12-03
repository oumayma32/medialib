using MediaLib.Api.Models;
using MediaLib.Api.Services;
using MediaLib.Shared;

namespace MediaLib.Tests;

public class RechercheTests
{
    public static Livre Ajouter(Fixture f, string titre, string? resume = null)
    {
        var n = f.Db.Livres.Count() + 1;
        var l = new Livre
        {
            Titre = titre, Resume = resume, Isbn = IsbnHelper.CompleterIsbn13($"978{n + 500:D9}"), AnneePublication = 1926,
            NombreExemplaires = 2, NombreDisponibles = 2, AuteurId = 1, CategorieId = 1,
        };
        f.Db.Livres.Add(l);
        f.Db.SaveChanges();
        return l;
    }

    [Theory]
    [InlineData("le meurtre de")]
    [InlineData("MEURTRE ACKROYD")]
    [InlineData("meurtré roger")]
    [InlineData("ackroid")]
    [InlineData("hugo")]
    public async Task Recherche_tolerante_casse_accents_et_fautes(string recherche)
    {
        using var f = new Fixture();
        Ajouter(f, "Le Meurtre de Roger Ackroyd");
        Ajouter(f, "Fondation");

        var r = await new LivreService(f.Db).RechercherAsync(new LivreFiltre { Recherche = recherche });

        Assert.Contains(r.Items, l => l.Titre == "Le Meurtre de Roger Ackroyd");
    }

    [Fact]
    public async Task Recherche_sans_rapport_ne_renvoie_rien()
    {
        using var f = new Fixture();
        Ajouter(f, "Fondation");

        var r = await new LivreService(f.Db).RechercherAsync(new LivreFiltre { Recherche = "zzzqqq" });

        Assert.Empty(r.Items);
    }

    [Fact]
    public void Normalisation_supprime_accents_apostrophes_et_casse()
    {
        Assert.Equal("l etranger", Texte.Normaliser("L'Étranger"));
        Assert.Equal("science fiction", Texte.Normaliser("  Science-Fiction "));
    }

    [Fact]
    public async Task References_d_images_sont_controlees()
    {
        using var f = new Fixture();

        Assert.True(await ValidationImages.ValiderAsync(f.Db, "avatar:5", avatars: true, externe: false));
        Assert.False(await ValidationImages.ValiderAsync(f.Db, "avatar:12", avatars: true, externe: false));
        Assert.False(await ValidationImages.ValiderAsync(f.Db, "avatar:1", avatars: false, externe: true));
        Assert.False(await ValidationImages.ValiderAsync(f.Db, "img:999", avatars: true, externe: true));
        Assert.False(await ValidationImages.ValiderAsync(f.Db, "https://exemple.tn/a.png", avatars: true, externe: false));
        Assert.True(await ValidationImages.ValiderAsync(f.Db, "https://exemple.tn/a.png", avatars: false, externe: true));
        Assert.False(await ValidationImages.ValiderAsync(f.Db, "javascript:alert(1)", avatars: true, externe: true));
    }

    [Fact]
    public async Task Une_image_d_un_autre_utilisateur_ne_peut_pas_servir_d_avatar()
    {
        using var f = new Fixture();
        f.Db.Images.Add(new Image { Id = 7, Contenu = [1, 2, 3], TypeMime = "image/png", ProprietaireId = "u2", CreeLe = DateTime.UtcNow });
        f.Db.SaveChanges();

        Assert.False(await ValidationImages.ValiderAsync(f.Db, "img:7", avatars: true, externe: false, proprietaire: "u1"));
        Assert.True(await ValidationImages.ValiderAsync(f.Db, "img:7", avatars: true, externe: false, proprietaire: "u2"));
    }

    [Fact]
    public void Avatars_predefinis_sont_des_svg_valides()
    {
        for (var i = 0; i < ImageRefs.NombreAvatars; i++)
        {
            var svg = AvatarSvg.Generer(i);
            Assert.StartsWith("<svg", svg);
            Assert.EndsWith("</svg>", svg);
        }
    }
}
