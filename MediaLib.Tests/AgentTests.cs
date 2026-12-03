using System.Text.Json.Nodes;
using MediaLib.Api.Agents;
using MediaLib.Api.Models;
using MediaLib.Api.Notifications;
using MediaLib.Api.Services;
using MediaLib.Shared;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace MediaLib.Tests;

public sealed class FauxLlm(bool disponible, params LlmReponse[] reponses) : ILocalLlm
{
    readonly Queue<LlmReponse> _file = new(reponses);
    public bool Planter { get; set; }
    public string Modele => "faux";
    public Task<bool> DisponibleAsync(CancellationToken ct) => Task.FromResult(disponible);

    public Task<LlmReponse> DiscuterAsync(IReadOnlyList<LlmMessage> messages, IReadOnlyList<LlmOutil> outils, CancellationToken ct)
    {
        if (Planter) throw new HttpRequestException("modèle arrêté");
        return Task.FromResult(_file.Count > 0 ? _file.Dequeue() : new LlmReponse("Terminé.", []));
    }

    public static LlmReponse Appel(string outil, string json) => new("", [new LlmAppel(outil, JsonNode.Parse(json))]);
    public static LlmReponse Texte(string texte) => new(texte, []);
}

public sealed class FauxAdmin : IAdminService
{
    public Task<IReadOnlyList<UtilisateurAdminDto>> ListerAsync() => Task.FromResult<IReadOnlyList<UtilisateurAdminDto>>([]);
    public Task<Resultat<bool>> ChangerRoleAsync(string adminId, string id, string role) => Task.FromResult(Resultat<bool>.Ok(true));
    public Task<Resultat<bool>> ChangerStatutAsync(string adminId, string id, bool actif) => Task.FromResult(Resultat<bool>.Ok(true));
}

public sealed class Agents
{
    public AgentsService Service { get; }
    public AgentCatalogue Catalogue { get; }

    public Agents(Fixture f, FauxLlm llm)
    {
        var db = f.Db;
        var time = f.Temps;
        var notif = new NotificationService(db, time, Options.Create(new NotificationsOptions()), NullLogger<NotificationService>.Instance);
        var livres = new LivreService(db);
        var auteurs = new AuteurService(db);
        var categories = new CategorieService(db);
        var emprunts = new EmpruntService(db, time, notif);
        var plan = new PlanificateurNotifications(db, notif, Options.Create(new NotificationsOptions()), Options.Create(new TarifsOptions()));
        var distributeur = new DistributeurNotifications(db, new SimulationSender(NullLogger<SimulationSender>.Instance), time, Options.Create(new NotificationsOptions()), notif);
        var store = new ActionStore(db, time);
        var runner = new AgentRunner(llm, store, Options.Create(new AgentsOptions()), time, NullLogger<AgentRunner>.Instance);
        Catalogue = new AgentCatalogue(livres, auteurs, categories, emprunts, new StatsService(db, time), new FauxAdmin(), notif, plan, distributeur,
            db, time, Options.Create(new TarifsOptions()), runner);
        var regles = new AssistantLocal(livres, emprunts, categories, auteurs);
        Service = new AgentsService(llm, Catalogue, runner, regles, store, db, time, Options.Create(new WhatsAppOptions()), NullLogger<AgentsService>.Instance);
    }

    public static AssistantRequest Requete(string question) =>
        new() { Messages = [new ChatMessageDto { Role = "user", Content = question }] };

    public static AgentContexte Personnel(string id = "u1") => new(id, "Karim", [Roles.Bibliothecaire]);
    public static AgentContexte Membre(string id = "u1") => new(id, "Amira", [Roles.Membre]);
    public static AgentContexte Visiteur() => new(null, "Visiteur", []);
}

public class AgentTests
{
    const string LivreValide =
        "{\"titre\":\"Hernani\",\"isbn\":\"9780306406157\",\"auteur\":\"Victor Hugo\",\"categorie\":\"Roman\",\"annee\":1830,\"exemplaires\":3,\"prix_tnd\":1.5,\"resume\":\"Drame romantique.\"}";

    static string Deleguer(string agent, string demande) =>
        JsonNode.Parse($"{{\"agent\":\"{agent}\",\"demande\":\"{demande}\"}}")!.ToJsonString();

    [Fact]
    public async Task L_agent_central_delegue_a_l_agent_catalogue_et_assemble_la_reponse()
    {
        using var f = new Fixture();
        f.AjouterLivre(2);
        var llm = new FauxLlm(true,
            FauxLlm.Appel("deleguer", Deleguer("catalogue", "Cherche livre 1")),
            FauxLlm.Appel("rechercher_livres", "{\"recherche\":\"livre 1\"}"),
            FauxLlm.Texte("J'ai trouvé Livre 1."),
            FauxLlm.Texte("Livre 1 est disponible."));
        var a = new Agents(f, llm);

        var rep = await a.Service.DiscuterAsync(Agents.Visiteur(), Agents.Requete("Cherche livre 1"), default);

        Assert.Equal("llm", rep.Mode);
        Assert.Equal("Livre 1 est disponible.", rep.Reponse);
        Assert.Contains(rep.Etapes, e => e.Agent == "catalogue" && e.Outil == "rechercher_livres" && e.Succes);
        Assert.Contains(rep.Etapes, e => e.Agent == "orchestrateur" && e.Outil == "deleguer");
        Assert.Single(rep.Livres);
    }

    [Fact]
    public async Task Une_ecriture_est_mise_en_attente_puis_executee_seulement_apres_confirmation()
    {
        using var f = new Fixture();
        var llm = new FauxLlm(true,
            FauxLlm.Appel("deleguer", Deleguer("catalogue", "Crée Hernani")),
            FauxLlm.Appel("creer_livre", LivreValide),
            FauxLlm.Texte("Action en attente."),
            FauxLlm.Texte("Confirmez la création de Hernani."));
        var a = new Agents(f, llm);
        var ctx = Agents.Personnel();

        var rep = await a.Service.DiscuterAsync(ctx, Agents.Requete("Crée le livre Hernani"), default);

        var action = Assert.Single(rep.Actions);
        Assert.Equal("catalogue", action.Agent);
        Assert.DoesNotContain(f.Db.Livres, l => l.Titre == "Hernani");

        var confirmation = await a.Service.ConfirmerAsync(Agents.Personnel(), action.Id);

        Assert.True(confirmation.Succes, confirmation.Message);
        var livre = Assert.Single(f.Db.Livres.Where(l => l.Titre == "Hernani"));
        Assert.Equal(1500, livre.PrixMillimes);
        Assert.Equal(3, livre.NombreExemplaires);
        var deuxieme = await a.Service.ConfirmerAsync(Agents.Personnel(), action.Id);
        Assert.False(deuxieme.Succes);
    }

    [Fact]
    public async Task Une_saisie_invalide_est_refusee_avec_l_isbn_corrige_et_sans_action()
    {
        using var f = new Fixture();
        var args = LivreValide.Replace("9780306406157", "9782000237544");
        var llm = new FauxLlm(true,
            FauxLlm.Appel("deleguer", Deleguer("catalogue", "Crée Hernani")),
            FauxLlm.Appel("creer_livre", args),
            FauxLlm.Texte("L'ISBN est invalide."),
            FauxLlm.Texte("Corrigez l'ISBN."));
        var a = new Agents(f, llm);
        var ctx = Agents.Personnel();

        var rep = await a.Service.DiscuterAsync(ctx, Agents.Requete("Crée Hernani"), default);

        Assert.Empty(rep.Actions);
        var trace = Assert.Single(ctx.Traces, t => t.Outil == "creer_livre");
        Assert.False(trace.Succes);
        Assert.Contains("9782000237549", trace.Sortie);
    }

    [Theory]
    [InlineData("{\"titre\":\"X\",\"isbn\":\"9780306406157\",\"auteur\":\"Victor Hugo\",\"categorie\":\"Roman\",\"annee\":3000,\"exemplaires\":1}", "Année")]
    [InlineData("{\"titre\":\"X\",\"isbn\":\"9780306406157\",\"auteur\":\"Victor Hugo\",\"categorie\":\"Roman\",\"annee\":2000,\"exemplaires\":5000}", "1000")]
    [InlineData("{\"titre\":\"X\",\"isbn\":\"9780306406157\",\"auteur\":\"Victor Hugo\",\"categorie\":\"Roman\",\"annee\":2000,\"exemplaires\":1,\"prix_tnd\":900}", "500")]
    [InlineData("{\"titre\":\"X\",\"isbn\":\"9780306406157\",\"auteur\":\"Inconnu Total\",\"categorie\":\"Roman\",\"annee\":2000,\"exemplaires\":1}", "inconnu")]
    [InlineData("{\"titre\":\"X\",\"isbn\":\"9780306406157\",\"auteur\":\"Victor Hugo\",\"categorie\":\"Cuisine\",\"annee\":2000,\"exemplaires\":1}", "Catégorie")]
    [InlineData("{\"titre\":\"X\"}", "manquants")]
    public async Task Les_champs_de_creation_sont_tous_controles(string args, string extrait)
    {
        using var f = new Fixture();
        var llm = new FauxLlm(true,
            FauxLlm.Appel("deleguer", Deleguer("catalogue", "Crée X")),
            FauxLlm.Appel("creer_livre", args),
            FauxLlm.Texte("Erreur."),
            FauxLlm.Texte("Corrigez."));
        var a = new Agents(f, llm);
        var ctx = Agents.Personnel();

        var rep = await a.Service.DiscuterAsync(ctx, Agents.Requete("Crée X"), default);

        Assert.Empty(rep.Actions);
        Assert.Contains(extrait, ctx.Traces.Single(t => t.Outil == "creer_livre").Sortie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Un_membre_ne_peut_pas_utiliser_les_outils_ni_les_agents_du_personnel()
    {
        using var f = new Fixture();
        var llm = new FauxLlm(true,
            FauxLlm.Appel("deleguer", Deleguer("catalogue", "Crée Hernani")),
            FauxLlm.Appel("creer_livre", LivreValide),
            FauxLlm.Texte("Impossible."),
            FauxLlm.Appel("deleguer", Deleguer("utilisateurs", "Liste les comptes")),
            FauxLlm.Texte("Agent inaccessible."));
        var a = new Agents(f, llm);
        var ctx = Agents.Membre();

        var rep = await a.Service.DiscuterAsync(ctx, Agents.Requete("Crée Hernani"), default);

        Assert.Empty(rep.Actions);
        Assert.DoesNotContain(f.Db.Livres, l => l.Titre == "Hernani");
        Assert.Contains("non autorisé", ctx.Traces.Single(t => t.Outil == "creer_livre").Sortie);
        Assert.Contains("inaccessible", ctx.Traces.Single(t => t.Agent == "orchestrateur" && t.Entree.Contains("utilisateurs")).Sortie);
    }

    [Fact]
    public async Task Une_action_ne_peut_etre_confirmee_que_par_son_proprietaire()
    {
        using var f = new Fixture();
        var llm = new FauxLlm(true,
            FauxLlm.Appel("deleguer", Deleguer("catalogue", "Crée Hernani")),
            FauxLlm.Appel("creer_livre", LivreValide),
            FauxLlm.Texte("En attente."),
            FauxLlm.Texte("Confirmez."));
        var a = new Agents(f, llm);
        var rep = await a.Service.DiscuterAsync(Agents.Personnel("u1"), Agents.Requete("Crée Hernani"), default);

        var intrus = await a.Service.ConfirmerAsync(Agents.Personnel("u2"), rep.Actions[0].Id);

        Assert.False(intrus.Succes);
        Assert.DoesNotContain(f.Db.Livres, l => l.Titre == "Hernani");
    }

    [Fact]
    public async Task Une_action_expiree_est_refusee()
    {
        using var f = new Fixture();
        var llm = new FauxLlm(true,
            FauxLlm.Appel("deleguer", Deleguer("catalogue", "Crée Hernani")),
            FauxLlm.Appel("creer_livre", LivreValide),
            FauxLlm.Texte("En attente."),
            FauxLlm.Texte("Confirmez."));
        var a = new Agents(f, llm);
        var rep = await a.Service.DiscuterAsync(Agents.Personnel(), Agents.Requete("Crée Hernani"), default);
        f.Temps.Advance(TimeSpan.FromMinutes(11));

        var r = await a.Service.ConfirmerAsync(Agents.Personnel(), rep.Actions[0].Id);

        Assert.False(r.Succes);
        Assert.Contains("expiré", r.Message);
    }

    [Fact]
    public async Task Un_emprunt_par_agent_envoie_un_whatsapp_avec_prix_et_date_limite()
    {
        using var f = new Fixture();
        var livre = f.AjouterLivre(2);
        livre.PrixMillimes = 1500;
        var u = f.Db.Users.Find("u1")!;
        u.Telephone = "+21622123456";
        u.WhatsAppActif = true;
        f.Db.SaveChanges();
        var llm = new FauxLlm(true,
            FauxLlm.Appel("deleguer", Deleguer("emprunts", "Emprunte le livre 1")),
            FauxLlm.Appel("emprunter_livre", $"{{\"livre_id\":{livre.Id}}}"),
            FauxLlm.Texte("En attente."),
            FauxLlm.Texte("Confirmez l'emprunt."));
        var a = new Agents(f, llm);
        var rep = await a.Service.DiscuterAsync(Agents.Membre(), Agents.Requete("Emprunte Livre 1"), default);

        var r = await a.Service.ConfirmerAsync(Agents.Membre(), rep.Actions[0].Id);

        Assert.True(r.Succes, r.Message);
        Assert.Contains("1,500 TND", r.Message);
        var message = Assert.Single(f.Db.Notifications.Where(n => n.Type == "emprunt"));
        Assert.Contains("1,500 TND", message.Contenu);
        Assert.Contains("11/12/2026", message.Contenu);
    }

    [Fact]
    public async Task Sans_modele_local_l_agent_central_repond_par_regles()
    {
        using var f = new Fixture();
        var a = new Agents(f, new FauxLlm(false));

        var rep = await a.Service.DiscuterAsync(Agents.Visiteur(), Agents.Requete("mes emprunts"), default);

        Assert.Equal("regles", rep.Mode);
        Assert.Contains("Connectez-vous", rep.Reponse);
    }

    [Fact]
    public async Task Si_le_modele_plante_en_cours_de_route_l_agent_bascule_sur_les_regles()
    {
        using var f = new Fixture();
        var a = new Agents(f, new FauxLlm(true) { Planter = true });

        var rep = await a.Service.DiscuterAsync(Agents.Visiteur(), Agents.Requete("mes emprunts"), default);

        Assert.Equal("regles", rep.Mode);
        Assert.Contains("Connectez-vous", rep.Reponse);
    }

    [Fact]
    public async Task Le_mode_regles_propose_un_emprunt_a_confirmer()
    {
        using var f = new Fixture();
        RechercheTests.Ajouter(f, "Le Petit Prince", "Un aviateur.");
        var a = new Agents(f, new FauxLlm(false));

        var rep = await a.Service.DiscuterAsync(Agents.Membre(), Agents.Requete("je veux emprunter le petit prince"), default);

        var action = Assert.Single(rep.Actions);
        Assert.Contains("Emprunter", action.Titre);
        Assert.Empty(f.Db.Emprunts);
    }

    [Fact]
    public async Task Les_agents_sont_filtres_selon_le_role()
    {
        using var f = new Fixture();
        var a = new Agents(f, new FauxLlm(true));

        var visiteur = a.Catalogue.Orchestrateur(Agents.Visiteur()).Outils[0].SchemaJson;
        var admin = a.Catalogue.Orchestrateur(new AgentContexte("u9", "Sonia", [Roles.Admin])).Outils[0].SchemaJson;

        Assert.Contains("catalogue", visiteur);
        Assert.Contains("controle", visiteur);
        Assert.DoesNotContain("utilisateurs", visiteur);
        Assert.DoesNotContain("communication", visiteur);
        Assert.Contains("utilisateurs", admin);
        Assert.Contains("analyse", admin);
    }

    [Fact]
    public async Task L_agent_controle_corrige_isbn_telephone_et_dates()
    {
        using var f = new Fixture();
        var a = new Agents(f, new FauxLlm(true));
        var ctx = Agents.Visiteur();
        var controle = a.Catalogue.Agents.Single(x => x.Nom == "controle");

        string Executer(string outil, string json) =>
            controle.Outils.Single(o => o.Nom == outil).Executer(JsonNode.Parse(json), ctx).Result;

        Assert.Contains("9782000237549", Executer("verifier_isbn", "{\"isbn\":\"9782000237544\"}"));
        Assert.Contains("+21622123456", Executer("verifier_telephone", "{\"telephone\":\"22 123 456\"}"));
        Assert.Contains("invalide", Executer("verifier_telephone", "{\"telephone\":\"12345678\"}"));
        Assert.Contains("invalide", Executer("verifier_date", "{\"date\":\"31/02/2026\"}"));
        Assert.Contains("valide", Executer("verifier_date", "{\"date\":\"25/12/2026\"}"));
        Assert.Contains("invalide", Executer("verifier_prix", "{\"prix_tnd\":900}"));
        Assert.Contains("1,500 TND", Executer("verifier_prix", "{\"prix_tnd\":\"1,5\"}"));
        await Task.CompletedTask;
    }
}
