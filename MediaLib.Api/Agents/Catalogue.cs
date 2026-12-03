using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json.Nodes;
using MediaLib.Api.Data;
using MediaLib.Api.Notifications;
using MediaLib.Api.Services;
using MediaLib.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MediaLib.Api.Agents;

public class AgentCatalogue(
    ILivreService livres, IAuteurService auteurs, ICategorieService categories, IEmpruntService emprunts,
    IStatsService stats, IAdminService admin, INotificationService notifications,
    PlanificateurNotifications planificateur, DistributeurNotifications distributeur,
    AppDbContext db, TimeProvider time, IOptions<TarifsOptions> tarifs, AgentRunner runner)
{
    IReadOnlyList<AgentDef>? _agents;

    public IReadOnlyList<AgentDef> Agents => _agents ??= Construire();

    public OutilAgent? TrouverOutil(string nom) => Agents.SelectMany(a => a.Outils).FirstOrDefault(o => o.Nom == nom);

    public AgentDef Orchestrateur(AgentContexte ctx)
    {
        var accessibles = Agents.Where(a => a.OutilsPour(ctx).Count > 0).ToList();
        var liste = string.Join("\n", accessibles.Select(a => $"- {a.Nom} : {a.Description}"));
        var enumeration = string.Join(",", accessibles.Select(a => $"\"{a.Nom}\""));

        var deleguer = new OutilAgent
        {
            Nom = "deleguer",
            Description = "Confie une demande à un agent spécialisé et renvoie sa réponse.",
            SchemaJson = $"{{\"type\":\"object\",\"properties\":{{\"agent\":{{\"type\":\"string\",\"enum\":[{enumeration}],\"description\":\"Nom de l'agent\"}},\"demande\":{{\"type\":\"string\",\"description\":\"Demande complète et précise : titres, identifiants, dates\"}}}},\"required\":[\"agent\",\"demande\"]}}",
            Resume = a => $"→ {Arg.Texte(a, "agent")} : {Arg.Texte(a, "demande", 100)}",
            Executer = async (a, c) =>
            {
                var nom = Arg.Texte(a, "agent");
                var demande = Arg.Texte(a, "demande", 800);
                if (nom is null || demande is null) return "Il faut préciser l'agent et la demande.";
                var agent = accessibles.FirstOrDefault(x => x.Nom == nom);
                if (agent is null) return $"Agent « {nom} » inconnu ou inaccessible. Agents disponibles : {string.Join(", ", accessibles.Select(x => x.Nom))}.";
                return await runner.ExecuterAsync(agent, demande, c, c.Jeton);
            },
        };

        return new AgentDef
        {
            Nom = "orchestrateur",
            Description = "Agent central qui dialogue avec l'utilisateur et coordonne les agents spécialisés.",
            Prompt = $"""
                Tu es l'agent central de la médiathèque MediaLib. Tu parles à l'utilisateur et tu coordonnes des agents spécialisés.
                Agents disponibles :
                {liste}
                Pour toute information ou action, appelle l'outil deleguer avec le bon agent et une demande claire et complète.
                Tu peux déléguer plusieurs fois (par exemple : vérifier une saisie avec controle, puis agir avec un autre agent).
                Si la demande est une simple salutation ou une question sur ton fonctionnement, réponds directement sans déléguer.
                """,
            Outils = [deleguer],
        };
    }

    IReadOnlyList<AgentDef> Construire() =>
    [
        new AgentDef
        {
            Nom = "catalogue",
            Description = "Recherche et gestion des livres, auteurs, catégories et stocks.",
            Prompt = "Tu es l'agent Catalogue de MediaLib : tu recherches des livres, donnes leurs détails (résumé, prix, disponibilité) et, pour le personnel, crées des livres ou ajustes les stocks.",
            Outils = OutilsCatalogue(),
        },
        new AgentDef
        {
            Nom = "emprunts",
            Description = "Emprunts, retours, retards et pénalités.",
            Prompt = "Tu es l'agent Emprunts de MediaLib : tu gères les emprunts (21 jours, 5 maximum par membre), les retours et les retards avec leurs pénalités.",
            Outils = OutilsEmprunts(),
        },
        new AgentDef
        {
            Nom = "communication",
            Description = "Notifications WhatsApp : rappels, alertes de retard, point du jour, journal, test.",
            Prompt = "Tu es l'agent Communication de MediaLib : tu gères les messages WhatsApp (confirmation d'emprunt avec prix et date limite, rappels avant l'échéance, alertes de retard, point du jour pour le personnel).",
            Outils = OutilsCommunication(),
        },
        new AgentDef
        {
            Nom = "utilisateurs",
            Description = "Administration des comptes : liste, rôles, activation (administrateur).",
            Prompt = "Tu es l'agent Utilisateurs de MediaLib : tu listes les comptes, changes les rôles et actives ou désactives des comptes (administrateur uniquement).",
            Outils = OutilsUtilisateurs(),
        },
        new AgentDef
        {
            Nom = "analyse",
            Description = "Statistiques et alertes de stock pour le personnel.",
            Prompt = "Tu es l'agent Analyse de MediaLib : tu fournis les statistiques d'activité et les alertes de stock au personnel.",
            Outils = OutilsAnalyse(),
        },
        new AgentDef
        {
            Nom = "controle",
            Description = "Contrôle de saisie : ISBN, téléphone, dates, prix.",
            Prompt = "Tu es l'agent Contrôle de MediaLib : tu vérifies les saisies (ISBN avec clé de contrôle, numéro de téléphone WhatsApp, dates jj/mm/aaaa, prix) et proposes la correction.",
            Outils = OutilsControle(),
        },
    ];

    static string Schema(string[] requis, params string[] proprietes) =>
        $"{{\"type\":\"object\",\"properties\":{{{string.Join(",", proprietes)}}},\"required\":[{string.Join(",", requis.Select(r => $"\"{r}\""))}]}}";

    static string P(string nom, string type, string description) =>
        $"\"{nom}\":{{\"type\":\"{type}\",\"description\":\"{description}\"}}";

    static string Fiche(LivreDto l) =>
        $"#{l.Id} « {l.Titre} » — {l.AuteurNom} ({l.AnneePublication}, {l.CategorieLibelle}) — {l.NombreDisponibles}/{l.NombreExemplaires} disponible(s) — {Argent.Prix(l.PrixMillimes)} — {(l.NoteMoyenne is double n ? n.ToString("0.0", CultureInfo.InvariantCulture) + "/5" : "non noté")}";

    static string Liste(IEnumerable<string> lignes, string vide) =>
        lignes.Any() ? string.Join("\n", lignes) : vide;

    static List<string> Erreurs(object dto)
    {
        var resultats = new List<ValidationResult>();
        Validator.TryValidateObject(dto, new ValidationContext(dto), resultats, true);
        return resultats.Select(r => r.ErrorMessage ?? "Valeur invalide.").ToList();
    }

    IReadOnlyList<OutilAgent> OutilsCatalogue() =>
    [
               new OutilAgent
        {
            Nom = "livres_similaires",
            Description = "Propose des livres proches d'un livre donné (même auteur ou même catégorie). Utilise-le quand l'utilisateur veut un livre similaire, proche ou dans le même genre qu'un titre.",
            SchemaJson = Schema(["titre"], P("titre", "string", "Titre du livre de référence, par exemple Le Petit Prince")),
            Resume = a => $"similaires à « {Arg.Texte(a, "titre")} »",
            Executer = async (a, c) =>
            {
                var titre = Arg.Texte(a, "titre");
                if (titre is null) return "Il faut préciser le titre du livre de référence.";
                var trouves = await livres.ChercherAsync(titre, 1);
                if (trouves.Count == 0) return $"Aucun livre trouvé pour « {titre} ».";
                var source = trouves[0];
                var liste = await livres.SimilairesAsync(source.Id, 6);
                c.Ajouter(liste);
                return $"Livre de référence : « {source.Titre} » ({source.CategorieLibelle}).\n"
                     + Liste(liste.Select(Fiche), "Aucun livre similaire au catalogue.");
            },
        },
        new OutilAgent
        {
            Nom = "details_livre",
            Description = "Détail complet d'un livre (résumé, prix, disponibilité) à partir de son identifiant.",
            SchemaJson = Schema(["id"], P("id", "integer", "Identifiant du livre")),
            Resume = a => $"livre #{Arg.Entier(a, "id")}",
            Executer = async (a, c) =>
            {
                if (Arg.Entier(a, "id") is not int id) return "Identifiant invalide.";
                var l = await livres.ObtenirAsync(id);
                if (l is null) return "Livre introuvable.";
                c.Ajouter([l]);
                return Fiche(l) + "\nRésumé : " + (string.IsNullOrWhiteSpace(l.Resume) ? "non renseigné." : l.Resume);
            },
        },
        new OutilAgent
        {
            Nom = "livres_populaires",
            Description = "Les livres les plus empruntés.",
            SchemaJson = Schema([]),
            Executer = async (a, c) =>
            {
                var liste = await livres.PopulairesAsync(6);
                c.Ajouter(liste);
                return Liste(liste.Select(Fiche), "Aucun emprunt pour le moment.");
            },
        },
        new OutilAgent
        {
            Nom = "lister_categories",
            Description = "Liste des catégories avec leur nombre de livres.",
            SchemaJson = Schema([]),
            Executer = async (a, c) => Liste((await categories.ListerAsync()).Select(x => $"{x.Libelle} ({x.NombreLivres} livre(s))"), "Aucune catégorie."),
        },
        new OutilAgent
        {
            Nom = "creer_livre",
            Description = "Crée un livre (personnel uniquement ; confirmation obligatoire). Tous les champs sont contrôlés.",
            Ecriture = true,
            ExigeConnexion = true,
            RolesAutorises = [Roles.Bibliothecaire, Roles.Admin],
            SchemaJson = Schema(["titre", "isbn", "auteur", "categorie", "annee", "exemplaires"],
                P("titre", "string", "Titre"), P("isbn", "string", "ISBN-10 ou ISBN-13"), P("auteur", "string", "Nom complet d'un auteur existant"),
                P("categorie", "string", "Libellé d'une catégorie existante"), P("annee", "integer", "Année de publication"),
                P("exemplaires", "integer", "Nombre d'exemplaires (1 à 1000)"), P("prix_tnd", "number", "Frais d'emprunt en dinars (0 à 500)"), P("resume", "string", "Résumé")),
            Resume = a => $"Créer le livre « {Arg.Texte(a, "titre")} » (ISBN {Arg.Texte(a, "isbn", 30)}, {Arg.Entier(a, "exemplaires")} exemplaire(s))",
            Valider = async (a, c) => (await ConstruireLivreAsync(a)).Erreur,
            Executer = async (a, c) =>
            {
                var (dto, erreur) = await ConstruireLivreAsync(a);
                if (dto is null) return erreur ?? "Saisie invalide.";
                var r = await livres.CreerAsync(dto);
                if (!r.Succes) return "Création refusée : " + r.Message;
                c.Ajouter([r.Valeur!]);
                return "Livre créé : " + Fiche(r.Valeur!);
            },
        },
        new OutilAgent
        {
            Nom = "ajuster_exemplaires",
            Description = "Modifie le nombre d'exemplaires d'un livre (personnel ; confirmation obligatoire).",
            Ecriture = true,
            ExigeConnexion = true,
            RolesAutorises = [Roles.Bibliothecaire, Roles.Admin],
            SchemaJson = Schema(["livre_id", "exemplaires"], P("livre_id", "integer", "Identifiant du livre"), P("exemplaires", "integer", "Nouveau nombre d'exemplaires (1 à 1000)")),
            Resume = a => $"Fixer à {Arg.Entier(a, "exemplaires")} exemplaire(s) le livre #{Arg.Entier(a, "livre_id")}",
            Valider = async (a, c) =>
            {
                if (Arg.Entier(a, "livre_id") is not int id) return "livre_id manquant ou invalide.";
                if (Arg.Entier(a, "exemplaires") is not int n || n < 1 || n > 1000) return "Le nombre d'exemplaires doit être un entier entre 1 et 1000.";
                var l = await livres.ObtenirAsync(id);
                if (l is null) return "Livre introuvable.";
                var empruntes = l.NombreExemplaires - l.NombreDisponibles;
                return n < empruntes ? $"Impossible : {empruntes} exemplaire(s) sont actuellement empruntés." : null;
            },
            Executer = async (a, c) =>
            {
                var id = Arg.Entier(a, "livre_id")!.Value;
                var n = Arg.Entier(a, "exemplaires")!.Value;
                var l = await livres.ObtenirAsync(id);
                if (l is null) return "Livre introuvable.";
                var dto = new LivreEditDto
                {
                    Titre = l.Titre, Isbn = l.Isbn, Resume = l.Resume, AnneePublication = l.AnneePublication, NombreExemplaires = n,
                    CouvertureUrl = l.CouvertureUrl, AuteurId = l.AuteurId, CategorieId = l.CategorieId, PrixMillimes = l.PrixMillimes,
                };
                var r = await livres.ModifierAsync(id, dto);
                return r.Succes ? "Stock mis à jour : " + Fiche(r.Valeur!) : "Modification refusée : " + r.Message;
            },
        },
    ];

    async Task<(LivreEditDto? Dto, string? Erreur)> ConstruireLivreAsync(JsonNode? a)
    {
        var manquants = new List<string>();
        var titre = Arg.Texte(a, "titre");
        var isbn = Arg.Texte(a, "isbn", 30);
        var nomAuteur = Arg.Texte(a, "auteur");
        var libelle = Arg.Texte(a, "categorie");
        var annee = Arg.Entier(a, "annee");
        var exemplaires = Arg.Entier(a, "exemplaires");
        if (titre is null) manquants.Add("titre");
        if (isbn is null) manquants.Add("isbn");
        if (nomAuteur is null) manquants.Add("auteur");
        if (libelle is null) manquants.Add("categorie");
        if (annee is null) manquants.Add("annee");
        if (exemplaires is null) manquants.Add("exemplaires");
        if (manquants.Count > 0) return (null, "Champs manquants : " + string.Join(", ", manquants) + ".");

        var tousAuteurs = await auteurs.ListerAsync();
        var cle = Texte.Normaliser(nomAuteur);
        var auteur = tousAuteurs.FirstOrDefault(x => Texte.Normaliser(x.Prenom + " " + x.Nom) == cle)
            ?? tousAuteurs.FirstOrDefault(x => Texte.Normaliser(x.Prenom + " " + x.Nom).Contains(cle) || cle.Contains(Texte.Normaliser(x.Nom)));
        if (auteur is null)
            return (null, $"Auteur « {nomAuteur} » inconnu. Auteurs existants : {string.Join(", ", tousAuteurs.Take(12).Select(x => x.Prenom + " " + x.Nom))}. Créez-le d'abord.");

        var categorie = (await categories.ListerAsync()).FirstOrDefault(x => Texte.Normaliser(x.Libelle) == Texte.Normaliser(libelle));
        if (categorie is null)
            return (null, $"Catégorie « {libelle} » inconnue. Catégories : {string.Join(", ", (await categories.ListerAsync()).Select(x => x.Libelle))}.");

        var prix = Arg.Nombre(a, "prix_tnd") ?? 0m;
        var dto = new LivreEditDto
        {
            Titre = titre!, Isbn = isbn!, Resume = Arg.Texte(a, "resume", 2000), AnneePublication = annee!.Value,
            NombreExemplaires = exemplaires!.Value, AuteurId = auteur.Id, CategorieId = categorie.Id,
            PrixMillimes = prix is < 0 or > 1000 ? -1 : (int)Math.Round(prix * 1000m),
        };
        var erreurs = Erreurs(dto);
        return erreurs.Count > 0 ? (null, string.Join(" ", erreurs)) : (dto, null);
    }

    IReadOnlyList<OutilAgent> OutilsEmprunts() =>
    [
        new OutilAgent
        {
            Nom = "mes_emprunts",
            RolesAutorises = [Roles.Membre],
            Description = "Emprunts de l'utilisateur connecté : en cours, retards, pénalités, historique.",
            ExigeConnexion = true,
            SchemaJson = Schema([]),
            Executer = async (a, c) =>
            {
                var liste = await emprunts.MesEmpruntsAsync(c.UserId!);
                return Liste(liste.Take(15).Select(e =>
                    $"#{e.Id} « {e.LivreTitre} » — retour prévu le {e.DateRetourPrevue:dd/MM/yyyy} — " +
                    (e.DateRetourEffective is not null ? "rendu" : e.EnRetard ? $"EN RETARD, pénalité {Argent.Format(e.PenaliteMillimes)}" : "en cours") +
                    $" — frais {Argent.Prix(e.PrixMillimes)}"), "Aucun emprunt.");
            },
        },
        new OutilAgent
        {
            Nom = "emprunter_livre",
            RolesAutorises = [Roles.Membre],
            Description = "Emprunte un livre pour l'utilisateur connecté (confirmation obligatoire). Durée 21 jours.",
            Ecriture = true,
            ExigeConnexion = true,
            SchemaJson = Schema(["livre_id"], P("livre_id", "integer", "Identifiant du livre")),
            Resume = a => $"Emprunter le livre #{Arg.Entier(a, "livre_id")}",
            Valider = async (a, c) =>
            {
                if (Arg.Entier(a, "livre_id") is not int id) return "livre_id manquant ou invalide.";
                var l = await livres.ObtenirAsync(id);
                if (l is null) return "Livre introuvable.";
                return l.NombreDisponibles <= 0 ? $"« {l.Titre} » n'a aucun exemplaire disponible." : null;
            },
            Executer = async (a, c) =>
            {
                var id = Arg.Entier(a, "livre_id")!.Value;
                var r = await emprunts.EmprunterAsync(c.UserId!, id);
                return r.Succes
                    ? $"Emprunt enregistré : « {r.Valeur!.LivreTitre} », frais {Argent.Prix(r.Valeur.PrixMillimes)}, à rendre avant le {r.Valeur.DateRetourPrevue:dd/MM/yyyy}."
                    : "Emprunt refusé : " + r.Message;
            },
        },
        new OutilAgent
        {
            Nom = "emprunts_en_retard",
            Description = "Liste des emprunts en retard avec pénalités (personnel). Filtre de dates facultatif jj/mm/aaaa.",
            ExigeConnexion = true,
            RolesAutorises = [Roles.Bibliothecaire, Roles.Admin],
            SchemaJson = Schema([], P("du", "string", "Date de début jj/mm/aaaa"), P("au", "string", "Date de fin jj/mm/aaaa")),
            Valider = (a, c) =>
            {
                var (du, e1) = Arg.Date(a, "du");
                var (au, e2) = Arg.Date(a, "au");
                if (e1 is not null || e2 is not null) return Task.FromResult<string?>(e1 ?? e2);
                return Task.FromResult<string?>(du is { } d && au is { } f && d > f ? "La date de fin doit être postérieure à la date de début." : null);
            },
            Executer = async (a, c) =>
            {
                var du = Arg.Date(a, "du").Date;
                var au = Arg.Date(a, "au").Date;
                var liste = await emprunts.ListerAsync(true, null,
                    du?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), au?.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
                return Liste(liste.Take(15).Select(e => $"#{e.Id} « {e.LivreTitre} » — {e.UtilisateurNom} — prévu le {e.DateRetourPrevue:dd/MM/yyyy} — pénalité {Argent.Format(e.PenaliteMillimes)}"),
                    "Aucun emprunt en retard.") + (liste.Count > 15 ? $"\n… et {liste.Count - 15} autre(s)." : "");
            },
        },
        new OutilAgent
        {
            Nom = "enregistrer_retour",
            Description = "Enregistre le retour d'un emprunt (personnel ; confirmation obligatoire).",
            Ecriture = true,
            ExigeConnexion = true,
            RolesAutorises = [Roles.Bibliothecaire, Roles.Admin],
            SchemaJson = Schema(["emprunt_id"], P("emprunt_id", "integer", "Identifiant de l'emprunt")),
            Resume = a => $"Enregistrer le retour de l'emprunt #{Arg.Entier(a, "emprunt_id")}",
            Valider = async (a, c) =>
            {
                if (Arg.Entier(a, "emprunt_id") is not int id) return "emprunt_id manquant ou invalide.";
                var r = await emprunts.ObtenirAsync(id, c.UserId!, true);
                if (!r.Succes) return "Emprunt introuvable.";
                return r.Valeur!.DateRetourEffective is not null ? "Ce retour est déjà enregistré." : null;
            },
            Executer = async (a, c) =>
            {
                var r = await emprunts.RetournerAsync(Arg.Entier(a, "emprunt_id")!.Value);
                return r.Succes
                    ? $"Retour enregistré : « {r.Valeur!.LivreTitre} ». Pénalité : {(r.Valeur.PenaliteMillimes > 0 ? Argent.Format(r.Valeur.PenaliteMillimes) : "aucune")}."
                    : "Retour refusé : " + r.Message;
            },
        },
    ];

    async Task<string?> VerifierEmpruntRappelAsync(JsonNode? a)
    {
        if (Arg.Entier(a, "emprunt_id") is not int id) return "emprunt_id manquant ou invalide.";
        var e = await db.Emprunts.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.DateRetourEffective, x.Utilisateur.WhatsAppActif, x.Utilisateur.Telephone }).FirstOrDefaultAsync();
        if (e is null) return "Emprunt introuvable.";
        if (e.DateRetourEffective is not null) return "Cet emprunt est déjà rendu.";
        return !e.WhatsAppActif || string.IsNullOrEmpty(e.Telephone) ? "L'emprunteur n'a pas activé WhatsApp (numéro absent ou notifications désactivées)." : null;
    }

    IReadOnlyList<OutilAgent> OutilsCommunication() =>
    [
        new OutilAgent
        {
            Nom = "journal_notifications",
            Description = "Derniers messages WhatsApp planifiés ou envoyés (personnel).",
            ExigeConnexion = true,
            RolesAutorises = [Roles.Bibliothecaire, Roles.Admin],
            SchemaJson = Schema([], P("limite", "integer", "Nombre de messages (1 à 30)")),
            Executer = async (a, c) =>
            {
                var limite = Math.Clamp(Arg.Entier(a, "limite") ?? 10, 1, 30);
                var liste = await notifications.ListerAsync(null, limite);
                return Liste(liste.Select(n => $"#{n.Id} [{n.Statut}] {n.Type} → {n.Destinataire} : {n.Contenu}"), "Aucun message.");
            },
        },
        new OutilAgent
        {
            Nom = "apercu_rappels",
            Description = "Aperçu des messages que l'agent enverrait maintenant (rappels, retards, point du jour), sans rien envoyer.",
            ExigeConnexion = true,
            RolesAutorises = [Roles.Bibliothecaire, Roles.Admin],
            SchemaJson = Schema([]),
            Executer = async (a, c) =>
            {
                var plan = await planificateur.CalculerAsync(time.GetUtcNow().UtcDateTime);
                return plan.Count == 0
                    ? "Aucun nouveau message à planifier."
                    : $"{plan.Count} message(s) à planifier :\n" + string.Join("\n", plan.Take(10).Select(p => $"• [{p.Type}] {p.Message.Texte}"));
            },
        },
        new OutilAgent
        {
            Nom = "lancer_rappels",
            Description = "Planifie et envoie maintenant les rappels et alertes dus (personnel ; confirmation obligatoire).",
            Ecriture = true,
            ExigeConnexion = true,
            RolesAutorises = [Roles.Bibliothecaire, Roles.Admin],
            SchemaJson = Schema([]),
            Resume = a => "Planifier et envoyer les rappels WhatsApp dus",
            Executer = async (a, c) =>
            {
                var n = await planificateur.PlanifierAsync(time.GetUtcNow().UtcDateTime);
                var envoyes = await distributeur.EnvoyerEnAttenteAsync(c.Jeton);
                return $"{n} message(s) planifié(s), {envoyes} envoyé(s) ou simulé(s).";
            },
        },
        new OutilAgent
        {
            Nom = "envoyer_rappel_emprunt",
            Description = "Envoie un rappel (ou une alerte de retard) WhatsApp à l'emprunteur d'un emprunt (personnel ; confirmation obligatoire).",
            Ecriture = true,
            ExigeConnexion = true,
            RolesAutorises = [Roles.Bibliothecaire, Roles.Admin],
            SchemaJson = Schema(["emprunt_id"], P("emprunt_id", "integer", "Identifiant de l'emprunt")),
            Resume = a => $"Envoyer un rappel WhatsApp pour l'emprunt #{Arg.Entier(a, "emprunt_id")}",
            Valider = (a, c) => VerifierEmpruntRappelAsync(a),
            Executer = async (a, c) =>
            {
                var id = Arg.Entier(a, "emprunt_id")!.Value;
                var e = await db.Emprunts.AsNoTracking().Where(x => x.Id == id).Select(x => new
                {
                    x.Id, x.UtilisateurId, x.Utilisateur.Prenom, x.Utilisateur.Telephone, Titre = x.Livre.Titre, x.DateRetourPrevue,
                }).FirstAsync();
                var maintenant = time.GetUtcNow().UtcDateTime;
                var echeance = notifications.VersLocal(e.DateRetourPrevue).Date;
                var delta = (echeance - notifications.VersLocal(maintenant).Date).Days;
                var tarif = tarifs.Value.PenaliteParJourMillimes;
                var message = delta < 0
                    ? ModelesMessages.AlerteRetard(e.Prenom, e.Titre, echeance, -delta, -delta * tarif)
                    : ModelesMessages.RappelRetour(e.Prenom, e.Titre, echeance, delta, tarif);
                await notifications.AjouterAsync(e.UtilisateurId, e.Telephone!, delta < 0 ? "retard" : "rappel", message, $"manuel:{e.Id}:{Guid.NewGuid():N}", false);
                return $"Message planifié pour {e.Prenom} (WhatsApp {Telephone.Masquer(e.Telephone)}).";
            },
        },
        new OutilAgent
        {
            Nom = "configurer_whatsapp",
            Description = "Enregistre ou modifie le numéro WhatsApp de l'utilisateur connecté et active ou désactive les notifications (confirmation obligatoire).",
            Ecriture = true,
            ExigeConnexion = true,
            SchemaJson = Schema(["actif"], P("telephone", "string", "Numéro, par exemple +216 22 123 456 ou 22123456"), P("actif", "boolean", "Activer les notifications")),
            Resume = a => $"{(Arg.Booleen(a, "actif") == false ? "Désactiver" : "Activer")} WhatsApp" + (Arg.Texte(a, "telephone", 30) is { } t && Telephone.TryNormaliser(t, out var n, out _) ? $" sur {Telephone.Masquer(n)}" : ""),
            Valider = (a, c) =>
            {
                var actif = Arg.Booleen(a, "actif") ?? true;
                var tel = Arg.Texte(a, "telephone", 30);
                if (!actif) return Task.FromResult<string?>(null);
                if (tel is null) return Task.FromResult<string?>("Numéro manquant pour activer WhatsApp.");
                return Task.FromResult(Telephone.TryNormaliser(tel, out _, out var erreur) ? null : erreur);
            },
            Executer = async (a, c) =>
            {
                var actif = Arg.Booleen(a, "actif") ?? true;
                var u = await db.Users.FirstAsync(x => x.Id == c.UserId);
                if (actif && Telephone.TryNormaliser(Arg.Texte(a, "telephone", 30), out var e164, out _)) u.Telephone = e164;
                u.WhatsAppActif = actif && !string.IsNullOrEmpty(u.Telephone);
                await db.SaveChangesAsync();
                if (u.WhatsAppActif) await notifications.ConfirmerActivationAsync(u.Id);
                return u.WhatsAppActif ? $"WhatsApp activé sur {Telephone.Masquer(u.Telephone)} : un message de confirmation est en route." : "Notifications WhatsApp désactivées.";
            },
        },
        new OutilAgent
        {
            Nom = "envoyer_message_test",
            Description = "Envoie un message WhatsApp de test à l'utilisateur connecté.",
            ExigeConnexion = true,
            SchemaJson = Schema([]),
            Executer = async (a, c) =>
            {
                var r = await notifications.EnvoyerTestAsync(c.UserId!);
                return r.Succes ? r.Valeur! : r.Message ?? "Envoi impossible.";
            },
        },
    ];

    IReadOnlyList<OutilAgent> OutilsUtilisateurs() =>
    [
        new OutilAgent
        {
            Nom = "lister_utilisateurs",
            Description = "Liste des comptes (administrateur), avec filtre facultatif sur le nom ou l'e-mail.",
            ExigeConnexion = true,
            RolesAutorises = [Roles.Admin],
            SchemaJson = Schema([], P("filtre", "string", "Texte à chercher")),
            Executer = async (a, c) =>
            {
                var filtre = Texte.Normaliser(Arg.Texte(a, "filtre"));
                var liste = (await admin.ListerAsync())
                    .Where(u => filtre.Length == 0 || Texte.Normaliser(u.Email + " " + u.Prenom + " " + u.Nom).Contains(filtre)).Take(15);
                return Liste(liste.Select(u => $"{u.Email} — {u.Prenom} {u.Nom} — {string.Join("/", u.Roles)} — {(u.Actif ? "actif" : "désactivé")}"), "Aucun utilisateur.");
            },
        },
        new OutilAgent
        {
            Nom = "changer_role",
            Description = "Change le rôle d'un compte (administrateur ; confirmation obligatoire). Rôles : Membre, Bibliothecaire, Admin.",
            Ecriture = true,
            ExigeConnexion = true,
            RolesAutorises = [Roles.Admin],
            SchemaJson = Schema(["email", "role"], P("email", "string", "E-mail du compte"), P("role", "string", "Membre, Bibliothecaire ou Admin")),
            Resume = a => $"Donner le rôle {Arg.Texte(a, "role")} à {Arg.Texte(a, "email")}",
            Valider = async (a, c) =>
            {
                var role = Arg.Texte(a, "role");
                if (role is null || !Roles.Tous.Contains(role)) return $"Rôle invalide. Rôles possibles : {string.Join(", ", Roles.Tous)}.";
                var email = Arg.Texte(a, "email");
                if (email is null || !new EmailAddressAttribute().IsValid(email)) return "Adresse e-mail invalide.";
                return (await admin.ListerAsync()).Any(u => u.Email.Equals(email, StringComparison.OrdinalIgnoreCase)) ? null : "Aucun compte avec cet e-mail.";
            },
            Executer = async (a, c) =>
            {
                var u = (await admin.ListerAsync()).First(x => x.Email.Equals(Arg.Texte(a, "email"), StringComparison.OrdinalIgnoreCase));
                var r = await admin.ChangerRoleAsync(c.UserId!, u.Id, Arg.Texte(a, "role")!);
                return r.Succes ? $"Rôle de {u.Email} changé en {Arg.Texte(a, "role")}." : "Refusé : " + r.Message;
            },
        },
        new OutilAgent
        {
            Nom = "changer_statut",
            Description = "Active ou désactive un compte (administrateur ; confirmation obligatoire).",
            Ecriture = true,
            ExigeConnexion = true,
            RolesAutorises = [Roles.Admin],
            SchemaJson = Schema(["email", "actif"], P("email", "string", "E-mail du compte"), P("actif", "boolean", "true pour activer, false pour désactiver")),
            Resume = a => $"{(Arg.Booleen(a, "actif") == true ? "Activer" : "Désactiver")} le compte {Arg.Texte(a, "email")}",
            Valider = async (a, c) =>
            {
                if (Arg.Booleen(a, "actif") is null) return "Précisez actif : true ou false.";
                var email = Arg.Texte(a, "email");
                if (email is null || !new EmailAddressAttribute().IsValid(email)) return "Adresse e-mail invalide.";
                return (await admin.ListerAsync()).Any(u => u.Email.Equals(email, StringComparison.OrdinalIgnoreCase)) ? null : "Aucun compte avec cet e-mail.";
            },
            Executer = async (a, c) =>
            {
                var u = (await admin.ListerAsync()).First(x => x.Email.Equals(Arg.Texte(a, "email"), StringComparison.OrdinalIgnoreCase));
                var actif = Arg.Booleen(a, "actif") == true;
                var r = await admin.ChangerStatutAsync(c.UserId!, u.Id, actif);
                return r.Succes ? $"Compte {u.Email} {(actif ? "activé" : "désactivé")}." : "Refusé : " + r.Message;
            },
        },
    ];

    IReadOnlyList<OutilAgent> OutilsAnalyse() =>
    [
        new OutilAgent
        {
            Nom = "statistiques",
            Description = "Indicateurs globaux : livres, membres, emprunts, retards, top des livres.",
            ExigeConnexion = true,
            RolesAutorises = [Roles.Bibliothecaire, Roles.Admin],
            SchemaJson = Schema([]),
            Executer = async (a, c) =>
            {
                var s = await stats.CalculerAsync();
                return $"{s.TotalLivres} titres ({s.TotalExemplaires} exemplaires), {s.TotalMembres} membres, {s.EmpruntsEnCours} emprunts en cours dont {s.EmpruntsEnRetard} en retard. "
                    + "Plus empruntés : " + string.Join(", ", s.TopLivres.Select(t => $"{t.Libelle} ({t.Valeur})")) + ".";
            },
        },
        new OutilAgent
        {
            Nom = "alertes_stock",
            Description = "Livres sans exemplaire disponible ou avec un seul exemplaire restant.",
            ExigeConnexion = true,
            RolesAutorises = [Roles.Bibliothecaire, Roles.Admin],
            SchemaJson = Schema([]),
            Executer = async (a, c) =>
            {
                var liste = await livres.StockCritiqueAsync(10);
                c.Ajouter(liste);
                return Liste(liste.Select(Fiche), "Aucune alerte de stock.");
            },
        },
    ];

    IReadOnlyList<OutilAgent> OutilsControle() =>
    [
        new OutilAgent
        {
            Nom = "verifier_isbn",
            Description = "Vérifie un ISBN-10 ou ISBN-13 (longueur et clé de contrôle) et propose l'ISBN corrigé.",
            SchemaJson = Schema(["isbn"], P("isbn", "string", "ISBN à vérifier")),
            Executer = (a, c) =>
            {
                var isbn = Arg.Texte(a, "isbn", 30);
                if (isbn is null) return Task.FromResult("ISBN manquant.");
                if (IsbnHelper.EstValide(isbn)) return Task.FromResult($"ISBN valide : {IsbnHelper.Normaliser(isbn)}.");
                var s = IsbnHelper.Suggestion(isbn);
                return Task.FromResult(s is null ? "ISBN invalide : il faut 10 ou 13 caractères." : $"ISBN invalide : clé de contrôle incorrecte. ISBN valide le plus proche : {s}.");
            },
        },
        new OutilAgent
        {
            Nom = "verifier_telephone",
            Description = "Vérifie un numéro WhatsApp (mobile) et le normalise au format international.",
            SchemaJson = Schema(["telephone"], P("telephone", "string", "Numéro à vérifier")),
            Executer = (a, c) =>
            {
                var tel = Arg.Texte(a, "telephone", 30);
                if (tel is null) return Task.FromResult("Numéro manquant.");
                return Task.FromResult(Telephone.TryNormaliser(tel, out var e164, out var erreur)
                    ? $"Numéro valide : {e164}." : "Numéro invalide : " + erreur);
            },
        },
        new OutilAgent
        {
            Nom = "verifier_date",
            Description = "Vérifie une date au format jj/mm/aaaa et la convertit.",
            SchemaJson = Schema(["date"], P("date", "string", "Date à vérifier")),
            Executer = (a, c) =>
            {
                var (date, erreur) = Arg.Date(a, "date");
                if (erreur is not null) return Task.FromResult(erreur);
                if (date is null) return Task.FromResult("Date manquante.");
                var jours = (date.Value.ToDateTime(TimeOnly.MinValue) - time.GetUtcNow().UtcDateTime.Date).Days;
                return Task.FromResult($"Date valide : {date:dd/MM/yyyy} ({date.Value.ToString("dddd", new CultureInfo("fr-FR"))}), {(jours < 0 ? $"il y a {-jours} jour(s)" : jours == 0 ? "aujourd'hui" : $"dans {jours} jour(s)")}.");
            },
        },
        new OutilAgent
        {
            Nom = "verifier_prix",
            Description = "Vérifie un prix en dinars (0 à 500 TND) et le convertit en millimes.",
            SchemaJson = Schema(["prix_tnd"], P("prix_tnd", "number", "Prix en dinars")),
            Executer = (a, c) =>
            {
                var prix = Arg.Nombre(a, "prix_tnd");
                if (prix is null) return Task.FromResult("Prix manquant ou non numérique.");
                if (prix < 0 || prix > 500) return Task.FromResult("Prix invalide : il doit être compris entre 0 et 500 TND.");
                var millimes = (int)Math.Round(prix.Value * 1000m);
                return Task.FromResult($"Prix valide : {Argent.Format(millimes)} ({millimes} millimes).");
            },
        },
    ];
}
