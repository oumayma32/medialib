using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MediaLib.Api.Data;
using MediaLib.Api.Models;
using MediaLib.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MediaLib.Api.Notifications;

public sealed record EnvoiResultat(bool Succes, string? FournisseurId, string? Erreur);

public interface INotificationSender
{
    bool EstSimulation { get; }
    Task<EnvoiResultat> EnvoyerAsync(Notification notification, CancellationToken ct);
}

public class SimulationSender(ILogger<SimulationSender> log) : INotificationSender
{
    public bool EstSimulation => true;

    public Task<EnvoiResultat> EnvoyerAsync(Notification n, CancellationToken ct)
    {
        log.LogInformation("WhatsApp (simulation) vers {Numero} : {Texte}", Telephone.Masquer(n.Destinataire), n.Contenu);
        return Task.FromResult(new EnvoiResultat(true, $"sim-{Guid.NewGuid():N}", null));
    }
}

public class CloudApiSender(HttpClient http, IOptions<WhatsAppOptions> options) : INotificationSender
{
    public bool EstSimulation => false;

    public async Task<EnvoiResultat> EnvoyerAsync(Notification n, CancellationToken ct)
    {
        var o = options.Value;
        if (string.IsNullOrWhiteSpace(o.Token) || string.IsNullOrWhiteSpace(o.PhoneNumberId))
            return new EnvoiResultat(false, null, "Configuration WhatsApp incomplète (Token ou PhoneNumberId).");

        var parametres = JsonSerializer.Deserialize<List<string>>(n.ParametresJson) ?? [];
        JsonObject corps = o.EnvoiTexte
    ? new JsonObject
    {
        ["messaging_product"] = "whatsapp",
        ["to"] = n.Destinataire.TrimStart('+'),
        ["type"] = "text",
        ["text"] = new JsonObject { ["body"] = n.Contenu },
    }
    : new JsonObject
    {
        ["messaging_product"] = "whatsapp",
        ["to"] = n.Destinataire.TrimStart('+'),
        ["type"] = "template",
        ["template"] = new JsonObject
        {
            ["name"] = n.Modele,
            ["language"] = new JsonObject { ["code"] = o.Langue },
            ["components"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "body",
                    ["parameters"] = new JsonArray(parametres.Select(p => (JsonNode)new JsonObject { ["type"] = "text", ["text"] = p }).ToArray()),
                },
            },
        },
    }; 

        using var requete = new HttpRequestMessage(HttpMethod.Post, $"{o.BaseUrl.TrimEnd('/')}/{o.ApiVersion}/{o.PhoneNumberId}/messages")
        {
            Content = new StringContent(corps.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        requete.Headers.Authorization = new AuthenticationHeaderValue("Bearer", o.Token);

        try
        {
            using var reponse = await http.SendAsync(requete, ct);
            var texte = await reponse.Content.ReadAsStringAsync(ct);
            if (!reponse.IsSuccessStatusCode) return new EnvoiResultat(false, null, ExtraireErreur(texte) ?? $"HTTP {(int)reponse.StatusCode}");
            var id = JsonNode.Parse(texte)?["messages"]?[0]?["id"]?.GetValue<string>();
            return new EnvoiResultat(true, id, null);
        }
        catch (HttpRequestException ex)
        {
            return new EnvoiResultat(false, null, "Réseau : " + ex.Message);
        }
        catch (TaskCanceledException)
        {
            return new EnvoiResultat(false, null, "Délai dépassé.");
        }
    }

    static string? ExtraireErreur(string corps)
    {
        try { return JsonNode.Parse(corps)?["error"]?["message"]?.GetValue<string>(); }
        catch (JsonException) { return null; }
    }
}

public class DistributeurNotifications(AppDbContext db, INotificationSender sender, TimeProvider time,
    IOptions<NotificationsOptions> options, INotificationService notifications)
{
    public bool DansFenetreEnvoi(DateTime maintenantUtc)
    {
        var heure = notifications.VersLocal(maintenantUtc).Hour;
        return heure >= options.Value.HeureDebutEnvoi && heure < options.Value.HeureFinEnvoi;
    }

    public async Task<int> EnvoyerEnAttenteAsync(CancellationToken ct = default)
    {
        var maintenant = time.GetUtcNow().UtcDateTime;
        var q = db.Notifications.Where(n => n.Statut == StatutNotification.Planifiee && n.PlanifieeLe <= maintenant);
        if (!DansFenetreEnvoi(maintenant)) q = q.Where(n => !n.Proactive);

        var lot = await q.OrderBy(n => n.PlanifieeLe).Take(20).ToListAsync(ct);
        var envoyees = 0;
        foreach (var n in lot)
        {
            n.Tentatives++;
            var r = await sender.EnvoyerAsync(n, ct);
            if (r.Succes)
            {
                n.Statut = sender.EstSimulation ? StatutNotification.Simulee : StatutNotification.Envoyee;
                n.EnvoyeeLe = maintenant;
                n.FournisseurId = r.FournisseurId;
                n.Erreur = null;
                envoyees++;
            }
            else
            {
                n.Erreur = r.Erreur is { Length: > 300 } e ? e[..300] : r.Erreur;
                if (n.Tentatives >= 3) n.Statut = StatutNotification.Echec;
                else n.PlanifieeLe = maintenant.AddMinutes(Math.Pow(2, n.Tentatives));
            }
        }
        await db.SaveChangesAsync(ct);
        return envoyees;
    }
}

public class ServiceNotifications(IServiceScopeFactory scopes, IOptions<NotificationsOptions> options,
    TimeProvider time, ILogger<ServiceNotifications> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken arret)
    {
        if (!options.Value.ServiceActif) return;
        var prochainPlan = DateTime.MinValue;
        using var minuteur = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(5, options.Value.IntervalleEnvoiSecondes)));
        try
        {
            while (await minuteur.WaitForNextTickAsync(arret))
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    var maintenant = time.GetUtcNow().UtcDateTime;
                    if (maintenant >= prochainPlan)
                    {
                        await scope.ServiceProvider.GetRequiredService<PlanificateurNotifications>().PlanifierAsync(maintenant);
                        prochainPlan = maintenant.AddMinutes(Math.Max(1, options.Value.IntervalleRappelsMinutes));
                    }
                    await scope.ServiceProvider.GetRequiredService<DistributeurNotifications>().EnvoyerEnAttenteAsync(arret);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log.LogError(ex, "Service de notifications : erreur pendant un cycle.");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
