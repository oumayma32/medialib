using MediaLib.Api.Data;
using MediaLib.Api.Models;
using MediaLib.Api.Notifications;
using MediaLib.Api.Services;
using MediaLib.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Text.Json.Nodes;
using System.Text.Json;


namespace MediaLib.Api.Agents;

public interface IAgentsService
{
    Task<AgentReponse> DiscuterAsync(AgentContexte ctx, AssistantRequest requete, CancellationToken ct);
    Task<AgentsStatutDto> StatutAsync(AgentContexte ctx, CancellationToken ct);
    Task<IReadOnlyList<TraceAgentDto>> TracesAsync(int max);
    Task<ConfirmationResultat> ConfirmerAsync(AgentContexte ctx, string id);
    Task<ConfirmationResultat> AnnulerAsync(AgentContexte ctx, string id);
    Task<IReadOnlyList<MessageHistoriqueDto>> HistoriqueAsync(string userId, int max);
    Task EffacerHistoriqueAsync(string userId);
}

public class AgentsService(ILocalLlm llm, AgentCatalogue catalogue, AgentRunner runner, AssistantLocal regles,
    ActionStore actions, AppDbContext db, TimeProvider time, IOptions<WhatsAppOptions> whatsApp,
    ILogger<AgentsService> log) : IAgentsService
{
    public async Task<AgentReponse> DiscuterAsync(AgentContexte ctx, AssistantRequest requete, CancellationToken ct)
    {
        var historique = Nettoyer(requete.Messages);
        if (historique.Count == 0)
            return new AgentReponse("Posez-moi une question sur le catalogue, vos emprunts ou vos notifications.", [], [], [], "regles");

        ctx.Jeton = ct;
        ctx.LivreContexteId = requete.LivreContexteId;
        string texte;
        var mode = "regles";

        if (!QuestionSimple(historique[^1].Content) && await llm.DisponibleAsync(ct))
        {
            try
            {
                var messages = historique.Select(m => new LlmMessage(m.Role, m.Content)).ToList();
                texte = await runner.ExecuterAsync(catalogue.Orchestrateur(ctx), messages, ctx, ct);
                mode = "llm";
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
            {
                log.LogWarning(ex, "Agents LLM indisponibles, bascule sur le moteur à règles.");
                ctx.Reinitialiser();
                texte = await RepondreParReglesAsync(ctx, historique[^1].Content);
            }
        }
        else
        {
            var direct = QuestionSimple(historique[^1].Content);
            texte = await RepondreParReglesAsync(ctx, historique[^1].Content, direct);
            if (direct) mode = "direct";
        }

        try
        {
            if (ctx.Traces.Count > 0)
            {
                db.TracesAgents.AddRange(ctx.Traces);
                await db.SaveChangesAsync(ct);
            }
        }
        catch (DbUpdateException ex)
        {
            log.LogWarning(ex, "Traces d'agents non enregistrées.");
        }
        if (ctx.UserId is { } uid)
        {
            try
            {
                var maintenant = time.GetUtcNow().UtcDateTime;
                db.MessagesAgents.Add(new MessageAgent { UtilisateurId = uid, Date = maintenant, Role = "user", Contenu = historique[^1].Content });
                db.MessagesAgents.Add(new MessageAgent
                {
                    UtilisateurId = uid,
                    Date = maintenant.AddMilliseconds(1),
                    Role = "assistant",
                    Contenu = texte,
                    DonneesJson = JsonSerializer.Serialize(new DonneesMessage(ctx.Livres.ToList(), ctx.Etapes.ToList())),
                });
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex)
            {
                log.LogWarning(ex, "Historique de conversation non enregistré.");
            }
        }
        return new AgentReponse(texte, ctx.Livres.ToList(), ctx.Actions.ToList(), ctx.Etapes.ToList(), mode);
    }

    async Task<string> RepondreParReglesAsync(AgentContexte ctx, string question, bool direct = false)
    {
        var texte = await regles.RepondreAsync(question, ctx);
        ctx.Etapes.Add(new EtapeAgentDto("moteur_regles", "recherche_guidee", direct ? "Réponse directe depuis le catalogue (sans modèle de langage)" : "Modèle local indisponible : réponse par règles", true, 0));
        if (ctx.Proposition is { } p && ctx.Connecte)
        {
            var outil = catalogue.TrouverOutil("emprunter_livre")!;
            await actions.ProposerAsync(ctx, "emprunts", outil, new JsonObject { ["livre_id"] = p.LivreId });
        }
        return texte;
    }

    public async Task<AgentsStatutDto> StatutAsync(AgentContexte ctx, CancellationToken ct)
    {
        var disponible = await llm.DisponibleAsync(ct);
        var agents = catalogue.Agents
            .Select(a => new AgentInfoDto(a.Nom, a.Description, a.Outils.Select(o => o.Nom + (o.Ecriture ? " (écriture, confirmée)" : "")).ToList(), a.OutilsPour(ctx).Count > 0))
            .ToList();
        return new AgentsStatutDto(disponible ? "llm" : "regles", llm.Modele, disponible, whatsApp.Value.Mode, agents);
    }

    public async Task<IReadOnlyList<TraceAgentDto>> TracesAsync(int max)
    {
        var traces = await db.TracesAgents.AsNoTracking().OrderByDescending(t => t.Id).Take(Math.Clamp(max, 1, 200)).ToListAsync();
        var ids = traces.Select(t => t.UtilisateurId).Where(i => i != null).Distinct().ToList();
        var noms = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Prenom + " " + u.Nom);
        return traces.Select(t => new TraceAgentDto(t.Id, t.Date, t.UtilisateurId is not null && noms.TryGetValue(t.UtilisateurId, out var n) ? n : "visiteur",
            t.Agent, t.Outil, t.Entree, t.Sortie, t.Succes, t.DureeMs)).ToList();
    }

    public async Task<ConfirmationResultat> ConfirmerAsync(AgentContexte ctx, string id)
    {
        if (ctx.UserId is null) return new ConfirmationResultat(false, "Connexion requise.");
        var action = await actions.ChargerAsync(id, ctx.UserId);
        if (action is null) return new ConfirmationResultat(false, "Action introuvable.");
        if (action.Statut != StatutAction.EnAttente) return new ConfirmationResultat(false, "Cette action a déjà été traitée.");
        if (action.ExpireLe < time.GetUtcNow().UtcDateTime)
        {
            await actions.MarquerAsync(action, StatutAction.Expiree);
            return new ConfirmationResultat(false, "Cette action a expiré : redemandez-la.");
        }

        var outil = catalogue.TrouverOutil(action.Outil);
        if (outil is null || !outil.AutorisePour(ctx))
        {
            await actions.MarquerAsync(action, StatutAction.Echec);
            return new ConfirmationResultat(false, "Action non autorisée avec vos droits actuels.");
        }

        var args = JsonNode.Parse(action.ArgumentsJson);
        var chrono = System.Diagnostics.Stopwatch.StartNew();
        string message;
        var succes = true;
        try
        {
            var erreur = outil.Valider is null ? null : await outil.Valider(args, ctx);
            if (erreur is not null)
            {
                await actions.MarquerAsync(action, StatutAction.Echec);
                return new ConfirmationResultat(false, "Saisie invalide : " + erreur);
            }
            message = await outil.Executer(args, ctx);
            await actions.MarquerAsync(action, StatutAction.Confirmee);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Échec de l'action {Outil}.", action.Outil);
            await actions.MarquerAsync(action, StatutAction.Echec);
            message = "L'action a échoué.";
            succes = false;
        }

        chrono.Stop();
        db.TracesAgents.Add(new TraceAgent
        {
            Date = time.GetUtcNow().UtcDateTime, UtilisateurId = ctx.UserId, Agent = action.Agent, Outil = action.Outil + " (confirmé)",
            Entree = ActionStore.Couper(action.ArgumentsJson, 600), Sortie = ActionStore.Couper(message, 600),
            Succes = succes, DureeMs = (int)chrono.ElapsedMilliseconds,
        });
        await db.SaveChangesAsync();
        return new ConfirmationResultat(succes, message);
    }

    public async Task<ConfirmationResultat> AnnulerAsync(AgentContexte ctx, string id)
    {
        if (ctx.UserId is null) return new ConfirmationResultat(false, "Connexion requise.");
        var action = await actions.ChargerAsync(id, ctx.UserId);
        if (action is null || action.Statut != StatutAction.EnAttente) return new ConfirmationResultat(false, "Action introuvable ou déjà traitée.");
        await actions.MarquerAsync(action, StatutAction.Annulee);
        return new ConfirmationResultat(true, "Action annulée.");
    }

    static List<ChatMessageDto> Nettoyer(IEnumerable<ChatMessageDto> messages)
    {
        var liste = messages
            .Where(m => m.Role is "user" or "assistant" && !string.IsNullOrWhiteSpace(m.Content))
            .Select(m => new ChatMessageDto { Role = m.Role, Content = m.Content.Length > 1500 ? m.Content[..1500] : m.Content })
            .TakeLast(12).ToList();
        while (liste.Count > 0 && liste[0].Role != "user") liste.RemoveAt(0);
        return liste.Count > 0 && liste[^1].Role == "user" ? liste : new List<ChatMessageDto>();
    }
    static bool QuestionSimple(string question)
    {
        var q = Texte.Normaliser(question);
        return new[] { "tous les livres", "liste des livres", "liste de livres", "liste tous", "lister", "catalogue",
                       "tous les auteurs", "liste des auteurs", "categories", "populair", "list all", "plus cher", "moins cher", "plus chere", "moins chere", "plus couteux", "moins couteux" }.Any(q.Contains);
    }
    record DonneesMessage(List<LivreDto> Livres, List<EtapeAgentDto> Etapes);

    public async Task<IReadOnlyList<MessageHistoriqueDto>> HistoriqueAsync(string userId, int max)
    {
        var lignes = await db.MessagesAgents.AsNoTracking()
            .Where(m => m.UtilisateurId == userId)
            .OrderByDescending(m => m.Date).ThenByDescending(m => m.Id)
            .Take(Math.Clamp(max, 1, 200)).ToListAsync();
        lignes.Reverse();
        return lignes.Select(m =>
        {
            DonneesMessage? d = null;
            if (!string.IsNullOrEmpty(m.DonneesJson))
                try { d = JsonSerializer.Deserialize<DonneesMessage>(m.DonneesJson); } catch (JsonException) { }
            return new MessageHistoriqueDto(m.Role, m.Contenu, d?.Livres ?? [], d?.Etapes ?? []);
        }).ToList();
    }

    public async Task EffacerHistoriqueAsync(string userId) =>
        await db.MessagesAgents.Where(m => m.UtilisateurId == userId).ExecuteDeleteAsync();
}
