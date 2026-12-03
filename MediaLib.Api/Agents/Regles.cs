using System.Globalization;
using System.Text;
using MediaLib.Api.Services;
using MediaLib.Shared;

namespace MediaLib.Api.Agents;

public class AssistantLocal(ILivreService livres, IEmpruntService emprunts, ICategorieService categories, IAuteurService auteurs)
{
    static readonly HashSet<string> Fillers = new(
    [
        "le", "la", "les", "l", "un", "une", "des", "de", "du", "d", "et", "en", "au", "aux", "a", "y", "il", "elle", "ce", "cet", "cette",
        "je", "tu", "vous", "moi", "me", "mon", "ma", "mes", "pour", "sur", "dans", "avec", "par", "qui", "que", "qu", "quel", "quelle", "quels",
        "quelles", "est", "sont", "ete", "etre", "s", "t", "ou", "si", "se", "on", "nous", "svp", "stp", "merci", "plait",
        "faire", "fais", "faites", "donne", "donnez", "veux", "voudrais", "aimerais", "peux", "pouvez", "peut", "puis", "pourriez", "avez", "avoir", "ai",
        "resume", "resumer", "resumes", "synopsis", "raconte", "racontez", "parle", "parler", "histoire", "propose", "proposer",
        "livre", "livres", "roman", "romans", "ouvrage", "ouvrages", "titre", "titres", "auteur", "ecrit", "ecrire", "oeuvre", "oeuvres",
        "disponible", "disponibles", "dispo", "emprunter", "emprunte", "reserver", "reserve", "prendre", "prends",
        "montre", "montrer", "trouve", "trouver", "cherche", "chercher", "recherche", "rechercher", "voir", "afficher",
        "note", "avis", "annee", "quand", "combien", "exemplaires", "exemplaire", "similaires", "similaire", "comme", "ressemble", "autre", "autres",
        "bonjour", "salut", "bonsoir", "aide", "aider", "lui", "celui", "ci", "la", "lui",
    ]);

    const string Aide =
        "Je peux chercher un livre ou un auteur (même avec une faute de frappe), résumer un livre, vérifier sa disponibilité, " +
        "vous recommander des lectures, afficher vos emprunts et préparer un emprunt.\n" +
        "Exemples : « résume Le Petit Prince », « livres de Camus », « un roman policier disponible », « est-il disponible ? ».";

    public async Task<string> RepondreAsync(string question, AgentContexte ctx)
    {
        var q = Texte.Normaliser(question);
        var mots = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (mots.Length == 0) return Aide;

        if (mots.Length <= 4 && A(mots, q, "bonjour", "salut", "bonsoir", "coucou", "hello")) return "Bonjour ! " + Aide;
        if (mots.Length <= 4 && A(mots, q, "merci")) return "Avec plaisir ! N'hésitez pas si vous cherchez autre chose.";
        if (mots.Length <= 9 && A(mots, q, "aide", "que sais", "que peux", "comment utiliser", "quoi faire")) return Aide;

        if (ctx.Staff && A(mots, q, "retard") && !q.Contains("mes "))
        {
            var enRetard = await emprunts.ListerAsync(true, null);
            if (enRetard.Count == 0) return "Aucun emprunt en retard.";
            return $"{enRetard.Count} emprunt(s) en retard :\n" + string.Join("\n", enRetard.Take(10).Select(e =>
                $"• #{e.Id} « {e.LivreTitre} » — {e.UtilisateurNom} — pénalité {Argent.Format(e.PenaliteMillimes)}"));
        }

        if (A(mots, q, "retard", "echeance", "a rendre", "mes emprunts", "mes livres", "mon compte", "mes lectures"))
            return await MesEmpruntsAsync(ctx);

        if (A(mots, q, "quels auteurs", "liste des auteurs", "tous les auteurs", "vos auteurs", "auteurs disponibles"))
        {
            var liste = (await auteurs.ListerAsync()).OrderByDescending(a => a.NombreLivres).Take(10).ToList();
            return "Auteurs du catalogue :\n" + string.Join("\n", liste.Select(a => $"• {a.Prenom} {a.Nom} ({a.NombreLivres} livre(s))"));
        }

        var toutes = await categories.ListerAsync();
        if (A(mots, q, "categori", "genres") && A(mots, q, "quel", "liste", "toutes", "existe", "avez", "propos"))
            return "Catégories disponibles :\n" + string.Join("\n", toutes.Select(c => $"• {c.Libelle} ({c.NombreLivres} livre(s))"));

        if (A(mots, q, "populair", "tendance", "plus emprunte", "plus lu", "plus demande", "mieux note", "meilleur"))
        {
            ctx.Ajouter(await livres.PopulairesAsync(6));
            return "Voici les livres les plus empruntés en ce moment :";
        }

        var trouvees = toutes
            .Select(c => (Categorie: c, Index: q.IndexOf(Texte.Normaliser(c.Libelle), StringComparison.Ordinal)))
            .Where(x => x.Index >= 0).OrderByDescending(x => x.Index).Select(x => x.Categorie).ToList();
        if (A(mots, q, "plus cher", "plus chere", "plus chers", "moins cher", "moins chere", "moins chers",
                "plus couteux", "moins couteux", "plus abordable", "prix le plus", "prix plus"))
        {
            var moins = A(mots, q, "moins cher", "moins chere", "moins chers", "moins couteux", "abordable", "prix le plus bas", "prix plus bas");
            var tousLesLivres = new List<LivreDto>();
            for (var page = 1; page <= 10; page++)
            {
                var p = await livres.RechercherAsync(new LivreFiltre { Page = page, PageSize = 50, Tri = "note", Desc = true });
                tousLesLivres.AddRange(p.Items);
                if (p.Items.Count == 0 || tousLesLivres.Count >= p.TotalCount) break;
            }
            if (A(mots, q, "dispon")) tousLesLivres = tousLesLivres.Where(l => l.NombreDisponibles > 0).ToList();
            if (tousLesLivres.Count == 0) return "Aucun livre trouvé.";
            var prixCible = moins ? tousLesLivres.Min(l => l.PrixMillimes) : tousLesLivres.Max(l => l.PrixMillimes);
            var gagnants = tousLesLivres.Where(l => l.PrixMillimes == prixCible).Take(5).ToList();
            ctx.Ajouter(gagnants);
            var superlatif = moins ? "moins" : "plus";
            return gagnants.Count == 1
                ? $"Le livre le {superlatif} cher est « {gagnants[0].Titre} » ({Argent.Prix(prixCible)})."
                : $"Les livres les {superlatif} chers coûtent {Argent.Prix(prixCible)} :";
        }

        if (A(mots, q, "tous les livres", "tous les ouvrages", "liste des livres", "liste de livres",
        "lister les livres", "liste tous", "liste moi tous", "catalogue", "list all", "all books"))
        {
            var tous = (await livres.RechercherAsync(new LivreFiltre { PageSize = 30, Tri = "note", Desc = true })).Items.AsEnumerable();
            var seulementDispo = A(mots, q, "dispon", "available");
            if (seulementDispo) tous = tous.Where(l => l.NombreDisponibles > 0);
            var liste = tous.ToList();
            ctx.Ajouter(liste, 30);
            return liste.Count == 0
                ? "Aucun livre disponible pour le moment."
                : $"Voici {liste.Count} livre(s) du catalogue{(seulementDispo ? " actuellement disponibles" : "")} :";
        }
        
        var cat = trouvees.FirstOrDefault();
        var motsCategorie = trouvees.SelectMany(c => Texte.Normaliser(c.Libelle).Split(' ')).ToHashSet();
        var termes = mots.Where(m => !Fillers.Contains(m) && !motsCategorie.Contains(m)).ToList();

        var anaphore = q.Contains("ce livre") || q.Contains("ce titre") || q.Contains("meme auteur") || A(mots, q, "celui")
            || mots.Contains("lui") || (mots.Length <= 7 && mots.Contains("il")) || (mots.Length <= 6 && mots[^1] is "le" or "la");

        var veutResume = A(mots, q, "resum", "synopsis", "raconte", "parle", "de quoi", "histoire");
        var veutAuteur = A(mots, q, "qui a ecrit", "ecrit par", "auteur", "ecrivain");
        var veutDispo = A(mots, q, "dispon", "exemplaire", "stock", "en rayon");
        var veutEmprunt = A(mots, q, "emprunt", "reserv", "prendre", "prends");
        var veutNote = A(mots, q, "note", "avis", "apprecie", "critique");
        var veutAnnee = A(mots, q, "annee", "quand", "publie", "date de");
        var veutSimilaire = A(mots, q, "similair", "simulair", "ressembl", "comme ", "meme genre",
    "meme style", "proche", "pres de", "du contexte", "dans le genre");
        var intentLivre = veutResume || veutAuteur || veutDispo || veutEmprunt || veutNote || veutAnnee || veutSimilaire;

        if (A(mots, q, "recommand", "conseil", "suggest", "que lire", "quoi lire", "idee de lecture", "idee de livre") && termes.Count == 0 && !anaphore)
        {
            var liste = ctx.UserId is null
                ? await livres.PopulairesAsync(6)
                : cat is null ? await livres.RecommandationsAsync(ctx.UserId, 6)
                : (await livres.RechercherAsync(new LivreFiltre { CategorieId = cat.Id, PageSize = 6, Tri = "note", Desc = true })).Items;
            ctx.Ajouter(liste);
            if (liste.Count == 0) return "Je n'ai rien à vous recommander pour le moment.";
            return ctx.UserId is null && cat is null
                ? "Connectez-vous pour des recommandations personnalisées. En attendant, voici les livres populaires :"
                : "Voici ce que je vous conseille :";
        }

        if (intentLivre && (termes.Count > 0 || anaphore))
        {
            var livre = await CibleAsync(termes, anaphore, ctx);
            if (livre is null)
                return termes.Count > 0
                    ? $"Je ne trouve aucun livre correspondant à « {string.Join(' ', termes)} ». Vérifiez l'orthographe ou demandez-moi une catégorie."
                    : "De quel livre parlez-vous ? Donnez-moi son titre.";
            ctx.Ajouter([livre]);
            return await ReponseLivreAsync(livre, ctx, veutResume, veutAuteur, veutDispo, veutEmprunt, veutNote, veutAnnee, veutSimilaire);
        }
        if (intentLivre && !veutDispo && !veutAuteur && termes.Count == 0)
            return "De quel livre parlez-vous ? Donnez-moi son titre.";

        IReadOnlyList<LivreDto> resultat;
        if (termes.Count > 0)
        {
            resultat = await livres.ChercherAsync(string.Join(' ', termes), 8);
            if (cat is not null)
            {
                var filtres = resultat.Where(l => l.CategorieId == cat.Id).ToList();
                if (filtres.Count > 0) resultat = filtres;
            }
        }
        else if (cat is not null)
            resultat = (await livres.RechercherAsync(new LivreFiltre { CategorieId = cat.Id, PageSize = 8, Tri = "note", Desc = true })).Items;
        else
            return Aide;

        if (veutDispo) resultat = resultat.Where(l => l.NombreDisponibles > 0).ToList();

        if (resultat.Count == 0)
            return termes.Count > 0
                ? $"Je n'ai rien trouvé pour « {string.Join(' ', termes)} ». Essayez un autre mot, une catégorie ({string.Join(", ", toutes.Select(c => c.Libelle))}) ou demandez les livres populaires."
                : "Aucun livre disponible dans cette catégorie pour le moment.";

        ctx.Ajouter(resultat);
        if (resultat.Count == 1)
            return await ReponseLivreAsync(resultat[0], ctx, true, false, false, false, false, false, false);

        var meme = termes.Count > 0 && resultat.All(l => l.AuteurId == resultat[0].AuteurId)
            && termes.All(t => Texte.Normaliser(resultat[0].AuteurNom).Contains(t));
        if (meme) return $"Livres de {resultat[0].AuteurNom} au catalogue :";
        return cat is not null && termes.Count == 0
            ? $"Voici des livres de la catégorie {cat.Libelle}{(veutDispo ? " disponibles" : "")} :"
            : $"J'ai trouvé {resultat.Count} livres :";
    }

    async Task<LivreDto?> CibleAsync(List<string> termes, bool anaphore, AgentContexte ctx)
    {
        if (termes.Count > 0)
        {
            var trouves = await livres.ChercherAsync(string.Join(' ', termes), 3);
            if (trouves.Count > 0) return trouves[0];
        }
        return anaphore && ctx.LivreContexteId is int id ? await livres.ObtenirAsync(id) : null;
    }

    async Task<string> ReponseLivreAsync(LivreDto l, AgentContexte ctx, bool resume, bool auteur, bool dispo, bool emprunt, bool note, bool annee, bool similaire)
    {
        var parties = new List<string>();

        if (emprunt)
        {
            if (ctx.UserId is null) return $"Connectez-vous pour emprunter « {l.Titre} ».";
            if (!ctx.PeutEmprunter) return "Le personnel n'emprunte pas de livres. Pour gérer les emprunts des membres, ouvrez « Suivi des emprunts ».";
            if (l.NombreDisponibles <= 0)
            {
                var autres = (await livres.SimilairesAsync(l.Id, 6)).Where(x => x.NombreDisponibles > 0).ToList();
                ctx.Ajouter(autres);
                return $"« {l.Titre} » est actuellement emprunté (aucun exemplaire disponible)." + (autres.Count > 0 ? " Voici des livres similaires disponibles :" : "");
            }
            ctx.Proposition = new PropositionEmprunt(l.Id, l.Titre);
            return $"Je peux emprunter « {l.Titre} » pour vous (retour sous {Regles.DureeEmpruntJours} jours). Confirmez ci-dessous.";
        }

        if (similaire)
        {
            var autres = await livres.SimilairesAsync(l.Id, 6);
            ctx.Ajouter(autres);
            return autres.Count > 0 ? $"Si vous aimez « {l.Titre} », voici des livres proches :" : $"Je n'ai pas de livre similaire à « {l.Titre} » pour le moment.";
        }

        if (auteur) parties.Add($"« {l.Titre} » a été écrit par {l.AuteurNom}.");
        if (annee) parties.Add($"« {l.Titre} » est paru en {l.AnneePublication}.");
        if (note) parties.Add($"Note des lecteurs : {Note(l)}.");
        if (dispo) parties.Add(Dispo(l));

        if (resume || parties.Count == 0)
        {
            var texte = string.IsNullOrWhiteSpace(l.Resume) ? "Je n'ai pas encore de résumé pour ce livre." : l.Resume;
            parties.Insert(0, $"« {l.Titre} » de {l.AuteurNom} ({l.AnneePublication}, {l.CategorieLibelle}).\n\n{texte}");
            if (!dispo) parties.Add($"Note : {Note(l)}. {Dispo(l)}");
        }
        return string.Join("\n", parties);
    }

    async Task<string> MesEmpruntsAsync(AgentContexte ctx)
    {
        if (ctx.UserId is null) return "Connectez-vous pour consulter vos emprunts.";
        if (!ctx.PeutEmprunter) return "Le personnel n'emprunte pas de livres. Pour gérer les emprunts des membres, ouvrez « Suivi des emprunts ».";
        var enCours = (await emprunts.MesEmpruntsAsync(ctx.UserId)).Where(e => e.DateRetourEffective is null).ToList();
        if (enCours.Count == 0) return "Vous n'avez aucun emprunt en cours.";
        var retards = enCours.Count(e => e.EnRetard);
        var sb = new StringBuilder();
        sb.Append($"Vous avez {enCours.Count} emprunt(s) en cours");
        sb.Append(retards > 0 ? $", dont {retards} en retard :" : " :");
        foreach (var e in enCours)
            sb.Append($"\n• {e.LivreTitre} — retour le {e.DateRetourPrevue.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}{(e.EnRetard ? " (en retard)" : "")}");
        return sb.ToString();
    }

    static string Dispo(LivreDto l) =>
        l.NombreDisponibles > 0 ? $"{l.NombreDisponibles} exemplaire(s) disponible(s) sur {l.NombreExemplaires}." : "Tous les exemplaires sont actuellement empruntés.";

    static string Note(LivreDto l) =>
        l.NoteMoyenne is double n ? $"{n.ToString("0.0", CultureInfo.InvariantCulture)}/5 ({l.NombreAvis} avis)" : "pas encore noté";

    static bool A(string[] mots, string q, params string[] racines) =>
        racines.Any(r => r.Contains(' ') || r.EndsWith(' ') ? q.Contains(r.Trim()) : mots.Any(m => m.StartsWith(r, StringComparison.Ordinal)));
}
