using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace MediaLib.Api.Agents;

public class AgentsOptions
{
    public string OllamaUrl { get; set; } = "http://localhost:11434";
    public string Modele { get; set; } = "qwen2.5:7b";
    public int MaxEtapes { get; set; } = 4;
    public int MaxAppelsOutils { get; set; } = 10;
    public double Temperature { get; set; } = 0.2;
}

public sealed record LlmAppel(string Nom, JsonNode? Arguments);

public sealed record LlmMessage(string Role, string Contenu, IReadOnlyList<LlmAppel>? Appels = null, string? NomOutil = null);

public sealed record LlmOutil(string Nom, string Description, JsonNode Schema);

public sealed record LlmReponse(string Texte, IReadOnlyList<LlmAppel> Appels);

public interface ILocalLlm
{
    string Modele { get; }
    Task<bool> DisponibleAsync(CancellationToken ct);
    Task<LlmReponse> DiscuterAsync(IReadOnlyList<LlmMessage> messages, IReadOnlyList<LlmOutil> outils, CancellationToken ct);
}

public class OllamaClient(HttpClient http, IOptions<AgentsOptions> options, ILogger<OllamaClient> log) : ILocalLlm
{
    static DateTime _verifieLe = DateTime.MinValue;
    static bool _disponible;

    public string Modele => options.Value.Modele;

    public async Task<bool> DisponibleAsync(CancellationToken ct)
    {
        if (DateTime.UtcNow - _verifieLe < TimeSpan.FromSeconds(20)) return _disponible;
        try
        {
            using var delai = CancellationTokenSource.CreateLinkedTokenSource(ct);
            delai.CancelAfter(TimeSpan.FromSeconds(3));
            using var rep = await http.GetAsync($"{options.Value.OllamaUrl.TrimEnd('/')}/api/tags", delai.Token);
            if (!rep.IsSuccessStatusCode) { _disponible = false; }
            else
            {
                var json = JsonNode.Parse(await rep.Content.ReadAsStringAsync(ct));
                var noms = (json?["models"] as JsonArray ?? new JsonArray()).Select(m => m?["name"]?.GetValue<string>() ?? "").ToList();
                _disponible = noms.Any(n => n.StartsWith(options.Value.Modele, StringComparison.OrdinalIgnoreCase));
                if (!_disponible) log.LogWarning("Ollama est joignable mais le modèle {Modele} n'est pas installé (ollama pull {Modele}).", options.Value.Modele, options.Value.Modele);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            _disponible = false;
        }
        _verifieLe = DateTime.UtcNow;
        return _disponible;
    }

    public async Task<LlmReponse> DiscuterAsync(IReadOnlyList<LlmMessage> messages, IReadOnlyList<LlmOutil> outils, CancellationToken ct)
    {
        var o = options.Value;
        var msgs = new JsonArray();
        foreach (var m in messages)
        {
            if (m.Role == "tool")
                msgs.Add(new JsonObject { ["role"] = "tool", ["content"] = m.Contenu, ["tool_name"] = m.NomOutil });
            else if (m.Role == "assistant" && m.Appels is { Count: > 0 })
                msgs.Add(new JsonObject
                {
                    ["role"] = "assistant",
                    ["content"] = m.Contenu,
                    ["tool_calls"] = new JsonArray(m.Appels.Select(a => (JsonNode)new JsonObject
                    {
                        ["function"] = new JsonObject { ["name"] = a.Nom, ["arguments"] = a.Arguments?.DeepClone() ?? new JsonObject() },
                    }).ToArray()),
                });
            else
                msgs.Add(new JsonObject { ["role"] = m.Role, ["content"] = m.Contenu });
        }

        var corps = new JsonObject
        {
            ["model"] = o.Modele,
            ["messages"] = msgs,
            ["stream"] = false,
            ["options"] = new JsonObject { ["temperature"] = o.Temperature, ["num_ctx"] = 4096 },
        };
        if (outils.Count > 0)
            corps["tools"] = new JsonArray(outils.Select(t => (JsonNode)new JsonObject
            {
                ["type"] = "function",
                ["function"] = new JsonObject { ["name"] = t.Nom, ["description"] = t.Description, ["parameters"] = t.Schema.DeepClone() },
            }).ToArray());

        using var requete = new HttpRequestMessage(HttpMethod.Post, $"{o.OllamaUrl.TrimEnd('/')}/api/chat")
        {
            Content = new StringContent(corps.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        using var reponse = await http.SendAsync(requete, ct);
        if (!reponse.IsSuccessStatusCode)
        {
            log.LogWarning("Ollama a répondu HTTP {Statut}.", (int)reponse.StatusCode);
            throw new HttpRequestException($"Ollama : HTTP {(int)reponse.StatusCode}");
        }

        var json = JsonNode.Parse(await reponse.Content.ReadAsStringAsync(ct)) ?? throw new JsonException("Réponse Ollama vide.");
        var message = json["message"];
        var texte = message?["content"]?.GetValue<string>() ?? "";
        var appels = new List<LlmAppel>();
        if (message?["tool_calls"] is JsonArray calls)
        {
            foreach (var c in calls)
            {
                var f = c?["function"];
                var nom = f?["name"]?.GetValue<string>();
                if (nom is null) continue;
                var args = f?["arguments"];
                if (args is JsonValue v && v.TryGetValue<string>(out var brut))
                {
                    try { args = JsonNode.Parse(brut); }
                    catch (JsonException) { args = null; }
                }
                appels.Add(new LlmAppel(nom, args?.DeepClone()));
            }
        }
        return new LlmReponse(texte, appels);
    }
}
