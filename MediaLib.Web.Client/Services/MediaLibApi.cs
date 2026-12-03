using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components.Forms;
using System.Text.Json;
using MediaLib.Shared;

namespace MediaLib.Web.Client.Services;

public record ApiResult<T>(T? Valeur, string? Erreur, int Status)
{
    public bool Ok => Erreur is null;
}

public class MediaLibApi(IHttpClientFactory factory)
{
    HttpClient Http => factory.CreateClient("Api");

    public Task<ApiResult<PagedResult<LivreDto>>> LivresAsync(LivreFiltre f) => Envoyer<PagedResult<LivreDto>>(HttpMethod.Get, $"api/livres?{f.ToQueryString()}");
    public Task<ApiResult<LivreDto>> LivreAsync(int id) => Envoyer<LivreDto>(HttpMethod.Get, $"api/livres/{id}");
    public Task<ApiResult<List<LivreDto>>> DerniersAsync(int n) => Envoyer<List<LivreDto>>(HttpMethod.Get, $"api/livres/recents?n={n}");
    public Task<ApiResult<List<LivreDto>>> PopulairesAsync(int n) => Envoyer<List<LivreDto>>(HttpMethod.Get, $"api/livres/populaires?n={n}");
    public Task<ApiResult<AgentReponse>> AgentsAsync(List<ChatMessageDto> messages, int? livreContexteId) => Envoyer<AgentReponse>(HttpMethod.Post, "api/agents/discussion", new AssistantRequest { Messages = messages, LivreContexteId = livreContexteId });
    public Task<ApiResult<ConfirmationResultat>> ConfirmerActionAsync(string id) => Envoyer<ConfirmationResultat>(HttpMethod.Post, $"api/agents/actions/{Uri.EscapeDataString(id)}/confirmer");
    
    public Task<ApiResult<ConfirmationResultat>> AnnulerActionAsync(string id) => Envoyer<ConfirmationResultat>(HttpMethod.Post, $"api/agents/actions/{Uri.EscapeDataString(id)}/annuler");
    public Task<ApiResult<List<MessageHistoriqueDto>>> HistoriqueAgentsAsync() => Envoyer<List<MessageHistoriqueDto>>(HttpMethod.Get, "api/agents/historique");
    public Task<ApiResult<bool>> EffacerHistoriqueAgentsAsync() => Envoyer<bool>(HttpMethod.Delete, "api/agents/historique");
    public Task<ApiResult<AgentsStatutDto>> StatutAgentsAsync() => Envoyer<AgentsStatutDto>(HttpMethod.Get, "api/agents");
    public Task<ApiResult<List<TraceAgentDto>>> TracesAgentsAsync() => Envoyer<List<TraceAgentDto>>(HttpMethod.Get, "api/agents/traces?max=40");
    public Task<ApiResult<List<NotificationDto>>> NotificationsAsync() => Envoyer<List<NotificationDto>>(HttpMethod.Get, "api/notifications?max=40");
    public Task<ApiResult<List<NotificationDto>>> MesNotificationsAsync() => Envoyer<List<NotificationDto>>(HttpMethod.Get, "api/notifications/moi");
    public Task<ApiResult<List<ModeleDto>>> ModelesWhatsAppAsync() => Envoyer<List<ModeleDto>>(HttpMethod.Get, "api/notifications/modeles");
    public Task<ApiResult<PlanificationResultat>> PlanifierAsync(bool apercu) => Envoyer<PlanificationResultat>(HttpMethod.Post, $"api/notifications/planifier?apercu={apercu.ToString().ToLowerInvariant()}");
    public Task<ApiResult<string>> TestWhatsAppAsync() => Envoyer<string>(HttpMethod.Post, "api/notifications/test");
    public Task<ApiResult<List<LivreDto>>> SimilairesAsync(int id) => Envoyer<List<LivreDto>>(HttpMethod.Get, $"api/livres/{id}/similaires");
    public Task<ApiResult<List<LivreDto>>> RecommandationsAsync() => Envoyer<List<LivreDto>>(HttpMethod.Get, "api/livres/recommandations");
    public Task<ApiResult<LivreDto>> CreerLivreAsync(LivreEditDto d) => Envoyer<LivreDto>(HttpMethod.Post, "api/livres", d);
    public Task<ApiResult<LivreDto>> ModifierLivreAsync(int id, LivreEditDto d) => Envoyer<LivreDto>(HttpMethod.Put, $"api/livres/{id}", d);
    public Task<ApiResult<bool>> SupprimerLivreAsync(int id) => Envoyer<bool>(HttpMethod.Delete, $"api/livres/{id}");

    public Task<ApiResult<List<AuteurDto>>> AuteursAsync() => Envoyer<List<AuteurDto>>(HttpMethod.Get, "api/auteurs");
    public Task<ApiResult<AuteurDto>> CreerAuteurAsync(AuteurEditDto d) => Envoyer<AuteurDto>(HttpMethod.Post, "api/auteurs", d);
    public Task<ApiResult<AuteurDto>> ModifierAuteurAsync(int id, AuteurEditDto d) => Envoyer<AuteurDto>(HttpMethod.Put, $"api/auteurs/{id}", d);
    public Task<ApiResult<bool>> SupprimerAuteurAsync(int id) => Envoyer<bool>(HttpMethod.Delete, $"api/auteurs/{id}");

    public Task<ApiResult<List<CategorieDto>>> CategoriesAsync() => Envoyer<List<CategorieDto>>(HttpMethod.Get, "api/categories");
    public Task<ApiResult<CategorieDto>> CreerCategorieAsync(CategorieEditDto d) => Envoyer<CategorieDto>(HttpMethod.Post, "api/categories", d);
    public Task<ApiResult<CategorieDto>> ModifierCategorieAsync(int id, CategorieEditDto d) => Envoyer<CategorieDto>(HttpMethod.Put, $"api/categories/{id}", d);
    public Task<ApiResult<bool>> SupprimerCategorieAsync(int id) => Envoyer<bool>(HttpMethod.Delete, $"api/categories/{id}");

    public Task<ApiResult<List<AvisDto>>> AvisAsync(int livreId) => Envoyer<List<AvisDto>>(HttpMethod.Get, $"api/livres/{livreId}/avis");
    public Task<ApiResult<AvisDto>> PublierAvisAsync(int livreId, AvisCreateDto d) => Envoyer<AvisDto>(HttpMethod.Post, $"api/livres/{livreId}/avis", d);

    public Task<ApiResult<EmpruntDto>> EmprunterAsync(int livreId) => Envoyer<EmpruntDto>(HttpMethod.Post, "api/emprunts", new EmpruntCreateDto { LivreId = livreId });
    public Task<ApiResult<List<EmpruntDto>>> MesEmpruntsAsync() => Envoyer<List<EmpruntDto>>(HttpMethod.Get, "api/emprunts/moi");
    public Task<ApiResult<List<EmpruntDto>>> EmpruntsAsync(bool enRetard, DateOnly? du = null, DateOnly? au = null)
    {
        var p = new List<string>();
        if (enRetard) p.Add("enRetard=true");
        if (du is { } d) p.Add($"du={d:yyyy-MM-dd}");
        if (au is { } a) p.Add($"au={a:yyyy-MM-dd}");
        return Envoyer<List<EmpruntDto>>(HttpMethod.Get, p.Count == 0 ? "api/emprunts" : "api/emprunts?" + string.Join('&', p));
    }
    public Task<ApiResult<EmpruntDto>> RetourAsync(int id) => Envoyer<EmpruntDto>(HttpMethod.Post, $"api/emprunts/{id}/retour");

    public Task<ApiResult<ProfilDto>> ProfilAsync() => Envoyer<ProfilDto>(HttpMethod.Get, "api/auth/moi");
    public Task<ApiResult<ProfilDto>> ModifierProfilAsync(ProfilEditDto d) => Envoyer<ProfilDto>(HttpMethod.Put, "api/auth/moi", d);
    public Task<ApiResult<List<UtilisateurAdminDto>>> UtilisateursAsync() => Envoyer<List<UtilisateurAdminDto>>(HttpMethod.Get, "api/admin/utilisateurs");
    public Task<ApiResult<bool>> ChangerRoleAsync(string id, string role) => Envoyer<bool>(HttpMethod.Put, $"api/admin/utilisateurs/{id}/role", new ChangerRoleDto { Role = role });
    public Task<ApiResult<bool>> ChangerStatutAsync(string id, bool actif) => Envoyer<bool>(HttpMethod.Put, $"api/admin/utilisateurs/{id}/statut", new StatutDto { Actif = actif });
    public Task<ApiResult<StatsDto>> StatsAsync() => Envoyer<StatsDto>(HttpMethod.Get, "api/stats");

    public async Task<ApiResult<ImageUploadResult>> TeleverserAsync(IBrowserFile fichier)
    {
        try
        {
            using var contenu = new MultipartFormDataContent();
            var flux = new StreamContent(fichier.OpenReadStream(2_000_000));
            flux.Headers.ContentType = new MediaTypeHeaderValue(string.IsNullOrWhiteSpace(fichier.ContentType) ? "application/octet-stream" : fichier.ContentType);
            contenu.Add(flux, "fichier", fichier.Name);
            using var rep = await Http.PostAsync("api/images", contenu);
            if (!rep.IsSuccessStatusCode) return new(default, await LireErreurAsync(rep), (int)rep.StatusCode);
            return new(await rep.Content.ReadFromJsonAsync<ImageUploadResult>(), null, (int)rep.StatusCode);
        }
        catch (HttpRequestException)
        {
            return new(default, "API injoignable. Vérifiez que MediaLib.Api est démarrée.", 0);
        }
        catch (IOException)
        {
            return new(default, "Fichier illisible ou trop volumineux (2 Mo maximum).", 0);
        }
    }

    async Task<ApiResult<T>> Envoyer<T>(HttpMethod methode, string url, object? corps = null)
    {
        try
        {
            using var requete = new HttpRequestMessage(methode, url);
            if (corps is not null) requete.Content = JsonContent.Create(corps, corps.GetType());
            using var rep = await Http.SendAsync(requete);
            if (!rep.IsSuccessStatusCode) return new(default, await LireErreurAsync(rep), (int)rep.StatusCode);
            if (rep.StatusCode == System.Net.HttpStatusCode.NoContent || rep.Content.Headers.ContentLength == 0)
                return new(default, null, (int)rep.StatusCode);
            return new(await rep.Content.ReadFromJsonAsync<T>(), null, (int)rep.StatusCode);
        }
        catch (HttpRequestException)
        {
            return new(default, "API injoignable. Vérifiez que MediaLib.Api est démarrée.", 0);
        }
    }

    public static async Task<string> LireErreurAsync(HttpResponseMessage rep)
    {
        try
        {
            var j = await rep.Content.ReadFromJsonAsync<JsonElement>();
            if (j.ValueKind == JsonValueKind.Object)
            {
                if (j.TryGetProperty("errors", out var e) && e.ValueKind == JsonValueKind.Object)
                    return string.Join(" ", e.EnumerateObject().SelectMany(p => p.Value.EnumerateArray().Select(x => x.GetString())));
                if (j.TryGetProperty("detail", out var d) && d.ValueKind == JsonValueKind.String) return d.GetString()!;
            }
        }
        catch { /* corps non JSON : message par défaut */ }
        return (int)rep.StatusCode switch
        {
            401 => "Veuillez vous connecter.",
            403 => "Action non autorisée pour votre rôle.",
            404 => "Ressource introuvable.",
            429 => "Trop de requêtes, patientez un instant.",
            var c => $"Erreur inattendue ({c}).",
        };
    }
}

public record ApiOptions(Uri BaseUri);

public class AssistantUi
{
    public bool Ouvert { get; private set; }
    public string? Question { get; set; }
    public event Action? Changed;

    public void Basculer() { Ouvert = !Ouvert; Changed?.Invoke(); }
    public void Fermer() { Ouvert = false; Changed?.Invoke(); }
    public void Ouvrir(string? question = null) { Ouvert = true; Question = question; Changed?.Invoke(); }
}

public static class Fmt
{
    public static string Date(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc).ToLocalTime().ToString("dd/MM/yyyy");
    public static string Date(DateTime? d) => d is null ? "—" : Date(d.Value);

    public static string Initiales(string nom) =>
        string.Concat(nom.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(m => char.ToUpperInvariant(m[0])));

    public static string? Resoudre(Uri baseUri, string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference)) return null;
        if (reference.StartsWith("avatar:", StringComparison.Ordinal)) return new Uri(baseUri, $"api/avatars/{reference[7..]}").ToString();
        if (reference.StartsWith("img:", StringComparison.Ordinal)) return new Uri(baseUri, $"api/images/{reference[4..]}").ToString();
        return reference;
    }

    public static int Graine(string texte) => texte.Aggregate(7, (h, c) => (h * 31 + c) & 0x7fffffff) % 1000;

    public static string Teinte(int id) =>
        $"background:linear-gradient(135deg,hsl({id * 53 % 360} 55% 42%),hsl({(id * 53 + 50) % 360} 60% 58%))";
}
