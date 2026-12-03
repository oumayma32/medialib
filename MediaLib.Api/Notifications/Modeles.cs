using System.Globalization;
using System.Text.RegularExpressions;
using MediaLib.Shared;

namespace MediaLib.Api.Notifications;

public sealed record MessagePret(string Modele, IReadOnlyList<string> Parametres, string Texte);

public sealed record ModeleDefinition(string Nom, string Corps, string Usage);

public static partial class ModelesMessages
{
    public const string Emprunt = "medialib_emprunt";
    public const string Rappel = "medialib_rappel";
    public const string Retard = "medialib_retard";
    public const string Retour = "medialib_retour";
    public const string Briefing = "medialib_briefing";
    public const string Alerte = "medialib_alerte";
    public const string Test = "medialib_test";

    public static readonly IReadOnlyList<ModeleDefinition> Definitions =
    [
        new(Emprunt, "Bonjour {{1}}, votre emprunt de « {{2}} » est confirmé. Frais : {{3}}. À rendre avant le {{4}}.", "Confirmation d'emprunt (membre)"),
        new(Rappel, "Bonjour {{1}}, rappel : « {{2}} » est à rendre le {{3}} ({{4}}). Pénalité de retard : {{5}} par jour.", "Rappel avant la date limite (membre)"),
        new(Retard, "Bonjour {{1}}, « {{2}} » devait être rendu le {{3}}. Retard : {{4}}. Pénalité actuelle : {{5}}.", "Alerte de retard (membre)"),
        new(Retour, "Merci {{1}}, le retour de « {{2}} » est enregistré. Pénalité : {{3}}.", "Confirmation de retour (membre)"),
        new(Briefing, "Bonjour {{1}}, point MediaLib du {{2}} : {{3}}.", "Point quotidien (bibliothécaire, admin)"),
        new(Alerte, "Alerte MediaLib : {{1}}.", "Alerte de contrôle ou de sécurité (personnel)"),
        new(Test, "Bonjour {{1}}, ceci est un message de test MediaLib. Vos notifications WhatsApp sont actives.", "Test et activation (tous)"),
    ];

    public static string Assainir(string? valeur, int max = 300)
    {
        var propre = EspacesMultiples().Replace((valeur ?? "").Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' '), " ").Trim();
        return propre.Length <= max ? propre : propre[..(max - 1)] + "…";
    }

    public static string Delai(int jours) => jours switch
    {
        < 0 => $"en retard de {-jours} jour(s)",
        0 => "aujourd'hui",
        1 => "demain",
        _ => $"dans {jours} jours",
    };

    public static string Duree(int jours) => jours <= 1 ? $"{jours} jour" : $"{jours} jours";

    static MessagePret Construire(string nom, params string[] valeurs)
    {
        var definition = Definitions.First(d => d.Nom == nom);
        var parametres = valeurs.Select(v => Assainir(v)).ToList();
        var texte = definition.Corps;
        for (var i = 0; i < parametres.Count; i++) texte = texte.Replace("{{" + (i + 1) + "}}", parametres[i]);
        return new MessagePret(nom, parametres, texte);
    }

    public static string Date(DateTime local) => local.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    public static MessagePret ConfirmationEmprunt(string prenom, string titre, int prixMillimes, DateTime dateLimiteLocale) =>
        Construire(Emprunt, prenom, titre, Argent.Prix(prixMillimes), Date(dateLimiteLocale));

    public static MessagePret RappelRetour(string prenom, string titre, DateTime dateLimiteLocale, int joursRestants, int penaliteJourMillimes) =>
        Construire(Rappel, prenom, titre, Date(dateLimiteLocale), Delai(joursRestants), Argent.Format(penaliteJourMillimes));

    public static MessagePret AlerteRetard(string prenom, string titre, DateTime dateLimiteLocale, int joursRetard, int penaliteMillimes) =>
        Construire(Retard, prenom, titre, Date(dateLimiteLocale), Duree(joursRetard), Argent.Format(penaliteMillimes));

    public static MessagePret ConfirmationRetour(string prenom, string titre, int penaliteMillimes) =>
        Construire(Retour, prenom, titre, penaliteMillimes > 0 ? Argent.Format(penaliteMillimes) : "aucune");

    public static MessagePret PointDuJour(string prenom, DateTime jourLocal, string resume) =>
        Construire(Briefing, prenom, Date(jourLocal), resume);

    public static MessagePret AlertePersonnel(string detail) => Construire(Alerte, detail);

    public static MessagePret MessageTest(string prenom) => Construire(Test, prenom);

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex EspacesMultiples();
}
