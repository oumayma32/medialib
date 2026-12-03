using System.ComponentModel.DataAnnotations;
using MediaLib.Api.Notifications;
using MediaLib.Shared;

namespace MediaLib.Tests;

public class TelephoneTests
{
    [Theory]
    [InlineData("+216 22 123 456", "+21622123456")]
    [InlineData("22123456", "+21622123456")]
    [InlineData("0021698123456", "+21698123456")]
    [InlineData("(+216) 55-123-456", "+21655123456")]
    [InlineData("+33 6 12 34 56 78", "+33612345678")]
    public void Numeros_valides_sont_normalises(string saisie, string attendu)
    {
        Assert.True(Telephone.TryNormaliser(saisie, out var e164, out var erreur), erreur);
        Assert.Equal(attendu, e164);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("12345678")]
    [InlineData("+216 7123456")]
    [InlineData("++21622123456")]
    [InlineData("21622123456+")]
    [InlineData("+216 72 123 456")]
    [InlineData("0612345678")]
    [InlineData("+1234")]
    public void Numeros_invalides_sont_refuses_avec_un_message(string saisie)
    {
        Assert.False(Telephone.TryNormaliser(saisie, out _, out var erreur));
        Assert.False(string.IsNullOrWhiteSpace(erreur));
    }

    [Fact]
    public void Le_numero_est_masque_dans_les_journaux()
    {
        Assert.Equal("+216 •• ••• 456", Telephone.Masquer("+21622123456"));
        Assert.DoesNotContain("22123", Telephone.Masquer("+21622123456"));
    }
}

public class ModelesMessagesTests
{
    [Fact]
    public void Confirmation_d_emprunt_contient_le_prix_et_la_date_limite()
    {
        var m = ModelesMessages.ConfirmationEmprunt("Amira", "Le Petit Prince", 1500, new DateTime(2026, 12, 11));

        Assert.Contains("1,500 TND", m.Texte);
        Assert.Contains("11/12/2026", m.Texte);
        Assert.Contains("Le Petit Prince", m.Texte);
        Assert.Equal(ModelesMessages.Emprunt, m.Modele);
        Assert.Equal(4, m.Parametres.Count);
    }

    [Fact]
    public void Un_livre_sans_frais_est_annonce_gratuit()
    {
        var m = ModelesMessages.ConfirmationEmprunt("Amira", "Fondation", 0, new DateTime(2026, 12, 11));

        Assert.Contains("gratuit", m.Texte);
    }

    [Fact]
    public void Les_parametres_ne_contiennent_ni_saut_de_ligne_ni_espaces_multiples()
    {
        var m = ModelesMessages.ConfirmationEmprunt("Amira\n", "Titre   sur\nplusieurs\tlignes", 500, new DateTime(2026, 12, 11));

        Assert.All(m.Parametres, p =>
        {
            Assert.DoesNotContain('\n', p);
            Assert.DoesNotContain('\t', p);
            Assert.DoesNotContain("  ", p);
        });
    }

    [Fact]
    public void Retard_annonce_la_penalite_et_la_duree()
    {
        var m = ModelesMessages.AlerteRetard("Amira", "Fondation", new DateTime(2026, 12, 11), 3, 600);

        Assert.Contains("3 jours", m.Texte);
        Assert.Contains("0,600 TND", m.Texte);
    }
}

public class ValidationSaisieTests
{
    static IList<ValidationResult> Valider(object o)
    {
        var resultats = new List<ValidationResult>();
        Validator.TryValidateObject(o, new ValidationContext(o), resultats, true);
        return resultats;
    }

    static LivreEditDto Livre() => new()
    {
        Titre = "Hernani", Isbn = "9780306406157", AuteurId = 1, CategorieId = 1, NombreExemplaires = 1,
        AnneePublication = 2000, PrixMillimes = 1000,
    };

    static InscriptionDto Inscription() => new() { Email = "a@b.tn", MotDePasse = "Abcdefg1", Nom = "Ben Salah", Prenom = "Ali" };

    [Fact]
    public void Livre_valide_ne_produit_aucune_erreur() => Assert.Empty(Valider(Livre()));

    [Fact]
    public void Isbn_a_cle_incorrecte_propose_la_correction()
    {
        var livre = Livre();
        livre.Isbn = "9782000237544";

        var erreurs = Valider(livre);

        Assert.Contains(erreurs, e => e.ErrorMessage!.Contains("9782000237549"));
    }

    [Theory]
    [InlineData(1300)]
    [InlineData(3000)]
    [InlineData(-5)]
    public void Annee_hors_limites_est_refusee(int annee)
    {
        var livre = Livre();
        livre.AnneePublication = annee;

        Assert.NotEmpty(Valider(livre));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(500_001)]
    public void Prix_hors_limites_est_refuse(int millimes)
    {
        var livre = Livre();
        livre.PrixMillimes = millimes;

        Assert.NotEmpty(Valider(livre));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1001)]
    public void Nombre_d_exemplaires_hors_limites_est_refuse(int exemplaires)
    {
        var livre = Livre();
        livre.NombreExemplaires = exemplaires;

        Assert.NotEmpty(Valider(livre));
    }

    [Fact]
    public void Whatsapp_sans_numero_est_refuse()
    {
        var i = Inscription();
        i.WhatsAppActif = true;

        Assert.NotEmpty(Valider(i));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("12345678")]
    public void Numero_whatsapp_invalide_est_refuse(string numero)
    {
        var i = Inscription();
        i.Telephone = numero;
        i.WhatsAppActif = true;

        Assert.NotEmpty(Valider(i));
    }

    [Fact]
    public void Numero_whatsapp_valide_est_accepte()
    {
        var i = Inscription();
        i.Telephone = "+216 22 123 456";
        i.WhatsAppActif = true;

        Assert.Empty(Valider(i));
    }

    [Theory]
    [InlineData("J0hn")]
    [InlineData("<script>")]
    [InlineData("  ")]
    public void Noms_invalides_sont_refuses(string nom)
    {
        var i = Inscription();
        i.Nom = nom;

        Assert.NotEmpty(Valider(i));
    }

    [Theory]
    [InlineData("Jean-Pierre O'Neil")]
    [InlineData("Ben Salah")]
    [InlineData("Éloïse")]
    public void Noms_composes_et_accentues_sont_acceptes(string nom)
    {
        var i = Inscription();
        i.Nom = nom;

        Assert.Empty(Valider(i));
    }
}
