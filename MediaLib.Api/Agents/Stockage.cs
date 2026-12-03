using System.Text.Json.Nodes;
using MediaLib.Api.Data;
using MediaLib.Api.Models;
using MediaLib.Shared;
using Microsoft.EntityFrameworkCore;

namespace MediaLib.Api.Agents;

public class ActionStore(AppDbContext db, TimeProvider time)
{
    const int MaxEnAttente = 5;

    public async Task<ActionProposeDto> ProposerAsync(AgentContexte ctx, string agent, OutilAgent outil, JsonNode? args)
    {
        var userId = ctx.UserId ?? throw new InvalidOperationException("Action sans utilisateur connecté.");
        var maintenant = time.GetUtcNow().UtcDateTime;

        var anciennes = await db.ActionsAgents.Where(a => a.UtilisateurId == userId && a.Statut == StatutAction.EnAttente)
            .OrderBy(a => a.CreeLe).ToListAsync();
        foreach (var a in anciennes.Take(Math.Max(0, anciennes.Count - MaxEnAttente + 1)))
            a.Statut = StatutAction.Annulee;

        var titre = outil.Resume?.Invoke(args) ?? outil.Description;
        var details = args?.ToJsonString() ?? "{}";
        var action = new ActionAgent
        {
            Id = Guid.NewGuid().ToString("N"), UtilisateurId = userId, Agent = agent, Outil = outil.Nom,
            ArgumentsJson = details, Titre = Couper(titre, 300), Details = Couper(details, 600),
            CreeLe = maintenant, ExpireLe = maintenant.AddMinutes(10), Statut = StatutAction.EnAttente,
        };
        db.ActionsAgents.Add(action);
        await db.SaveChangesAsync();

        var dto = new ActionProposeDto(action.Id, agent, action.Titre, action.Details);
        ctx.Actions.Add(dto);
        return dto;
    }

    public Task<ActionAgent?> ChargerAsync(string id, string userId) =>
        db.ActionsAgents.FirstOrDefaultAsync(a => a.Id == id && a.UtilisateurId == userId);

    public async Task MarquerAsync(ActionAgent action, StatutAction statut)
    {
        action.Statut = statut;
        await db.SaveChangesAsync();
    }

    public static string Couper(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
}
