using System.Globalization;
using System.Text.Json.Nodes;
using MediaLib.Api.Models;
using MediaLib.Shared;

namespace MediaLib.Api.Agents;

public sealed record PropositionEmprunt(int LivreId, string Titre);

public class AgentContexte(string? userId, string nom, IEnumerable<string> roles)
{
    public string? UserId { get; } = userId;
    public string Nom { get; } = nom;
    public HashSet<string> RolesUtilisateur { get; } = new(roles);
    public bool Connecte => UserId is not null;
    public bool Staff => RolesUtilisateur.Contains(Roles.Bibliothecaire) || RolesUtilisateur.Contains(Roles.Admin);
    public bool Admin => RolesUtilisateur.Contains(Roles.Admin);
    public bool PeutEmprunter => Connecte && !Staff;
    public int? LivreContexteId { get; set; }
    public CancellationToken Jeton { get; set; }
    public int AppelsOutils { get; set; }
    public int MaxAppelsOutils { get; set; } = 10;
    public List<LivreDto> Livres { get; } = [];
    public List<ActionProposeDto> Actions { get; } = [];
    public List<EtapeAgentDto> Etapes { get; } = [];
    public List<TraceAgent> Traces { get; } = [];
    public PropositionEmprunt? Proposition { get; set; }

    public void Ajouter(IEnumerable<LivreDto> livres, int max = 8)
    {
        foreach (var l in livres)
            if (Livres.Count < max && Livres.All(x => x.Id != l.Id)) Livres.Add(l);
    }

    public void Reinitialiser()
    {
        Livres.Clear();
        Actions.Clear();
        Etapes.Clear();
        Traces.Clear();
        Proposition = null;
        AppelsOutils = 0;
    }
}

public sealed class OutilAgent
{
    public required string Nom { get; init; }
    public required string Description { get; init; }
    public required string SchemaJson { get; init; }
    public bool Ecriture { get; init; }
    public bool ExigeConnexion { get; init; }
    public string[] RolesAutorises { get; init; } = [];
    public Func<JsonNode?, AgentContexte, Task<string?>>? Valider { get; init; }
    public required Func<JsonNode?, AgentContexte, Task<string>> Executer { get; init; }
    public Func<JsonNode?, string>? Resume { get; init; }

    public bool AutorisePour(AgentContexte c) =>
        (!ExigeConnexion || c.Connecte) && (RolesAutorises.Length == 0 || RolesAutorises.Any(r => c.RolesUtilisateur.Contains(r)));
}

public sealed class AgentDef
{
    public required string Nom { get; init; }
    public required string Description { get; init; }
    public required string Prompt { get; init; }
    public required IReadOnlyList<OutilAgent> Outils { get; init; }

    public IReadOnlyList<OutilAgent> OutilsPour(AgentContexte c) => Outils.Where(o => o.AutorisePour(c)).ToList();
}

public static class Arg
{
    static readonly string[] Formats = ["dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd"];

    public static string? Texte(JsonNode? a, string cle, int max = 200)
    {
        if (a?[cle] is JsonValue v)
        {
            string? s = null;
            if (v.TryGetValue<string>(out var texte)) s = texte;
            else if (v.TryGetValue<int>(out var n)) s = n.ToString(CultureInfo.InvariantCulture);
            if (!string.IsNullOrWhiteSpace(s))
            {
                var propre = s.Trim();
                return propre.Length > max ? propre[..max] : propre;
            }
        }
        return null;
    }

    public static int? Entier(JsonNode? a, string cle)
    {
        if (a?[cle] is not JsonValue v) return null;
        if (v.TryGetValue<int>(out var n)) return n;
        if (v.TryGetValue<double>(out var d) && Math.Abs(d % 1) < 1e-9 && Math.Abs(d) < int.MaxValue) return (int)d;
        if (v.TryGetValue<string>(out var s) && int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var m)) return m;
        return null;
    }

    public static decimal? Nombre(JsonNode? a, string cle)
    {
        if (a?[cle] is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return (decimal)d;
        if (v.TryGetValue<string>(out var s) &&
            decimal.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var m)) return m;
        return null;
    }

    public static bool? Booleen(JsonNode? a, string cle)
    {
        if (a?[cle] is not JsonValue v) return null;
        if (v.TryGetValue<bool>(out var b)) return b;
        if (v.TryGetValue<string>(out var s))
        {
            var t = s.Trim().ToLowerInvariant();
            if (t is "true" or "oui" or "vrai" or "1") return true;
            if (t is "false" or "non" or "faux" or "0") return false;
        }
        return null;
    }

    public static (DateOnly? Date, string? Erreur) Date(JsonNode? a, string cle)
    {
        var s = Texte(a, cle, 20);
        if (s is null) return (null, null);
        if (!DateOnly.TryParseExact(s, Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            return (null, $"Date « {s} » invalide : utilisez le format jj/mm/aaaa (ex. 25/12/2026).");
        if (d < new DateOnly(2000, 1, 1) || d > new DateOnly(2100, 12, 31))
            return (null, $"Date {d:dd/MM/yyyy} hors limites (entre 2000 et 2100).");
        return (d, null);
    }
}
