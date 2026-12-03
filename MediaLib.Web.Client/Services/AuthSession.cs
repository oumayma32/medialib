using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using MediaLib.Shared;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.JSInterop;

namespace MediaLib.Web.Client.Services;

public class TokenStorage(IJSRuntime js)
{
    const string Cle = "medialib.auth";

    public async Task<AuthResponse?> LireAsync()
    {
        try
        {
            var json = await js.InvokeAsync<string?>("localStorage.getItem", Cle);
            return string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<AuthResponse>(json);
        }
        catch { return null; }
    }

    public async Task EcrireAsync(AuthResponse a) =>
        await js.InvokeVoidAsync("localStorage.setItem", Cle, JsonSerializer.Serialize(a));

    public async Task EffacerAsync() => await js.InvokeVoidAsync("localStorage.removeItem", Cle);
}

public class AuthSession(TokenStorage stockage, IHttpClientFactory factory)
{
    readonly SemaphoreSlim _verrou = new(1, 1);
    public event Action? Changed;

    HttpClient Anonyme => factory.CreateClient("ApiAnonyme");

    public async Task<string?> JetonAsync()
    {
        var s = await stockage.LireAsync();
        if (s is null) return null;
        if (s.ExpireLe > DateTimeOffset.UtcNow.AddSeconds(30)) return s.AccessToken;
        return await RafraichirAsync();
    }

    public Task<string?> RenouvelerAsync() => RafraichirAsync(true);

    async Task<string?> RafraichirAsync(bool forcer = false)
    {
        string? resultat = null;
        var notifier = false;
        await _verrou.WaitAsync();
        try
        {
            var s = await stockage.LireAsync();
            if (s is null) return null;
            if (!forcer && s.ExpireLe > DateTimeOffset.UtcNow.AddSeconds(30)) return s.AccessToken;

            try
            {
                var rep = await Anonyme.PostAsJsonAsync("api/auth/refresh", new RefreshDto { RefreshToken = s.RefreshToken });
                if (rep.IsSuccessStatusCode && await rep.Content.ReadFromJsonAsync<AuthResponse>() is { } neuf)
                {
                    await stockage.EcrireAsync(neuf);
                    resultat = neuf.AccessToken;
                    notifier = forcer;
                }
                else { await stockage.EffacerAsync(); notifier = true; }
            }
            catch (HttpRequestException) { return null; }
        }
        finally { _verrou.Release(); }
        if (notifier) Changed?.Invoke();
        return resultat;
    }

    public async Task<string?> ConnexionAsync(ConnexionDto dto)
    {
        try
        {
            var rep = await Anonyme.PostAsJsonAsync("api/auth/connexion", dto);
            if (!rep.IsSuccessStatusCode) return await MediaLibApi.LireErreurAsync(rep);
            await stockage.EcrireAsync((await rep.Content.ReadFromJsonAsync<AuthResponse>())!);
            Changed?.Invoke();
            return null;
        }
        catch (HttpRequestException) { return "API injoignable. Vérifiez que MediaLib.Api est démarrée."; }
    }

    public async Task<string?> InscriptionAsync(InscriptionDto dto)
    {
        try
        {
            var rep = await Anonyme.PostAsJsonAsync("api/auth/inscription", dto);
            if (!rep.IsSuccessStatusCode) return await MediaLibApi.LireErreurAsync(rep);
            return await ConnexionAsync(new ConnexionDto { Email = dto.Email, MotDePasse = dto.MotDePasse });
        }
        catch (HttpRequestException) { return "API injoignable. Vérifiez que MediaLib.Api est démarrée."; }
    }

    public async Task DeconnexionAsync()
    {
        var s = await stockage.LireAsync();
        if (s is not null)
        {
            try { await Anonyme.PostAsJsonAsync("api/auth/deconnexion", new RefreshDto { RefreshToken = s.RefreshToken }); }
            catch { /* hors ligne : on efface quand même la session locale */ }
        }
        await ExpirerLocalAsync();
    }

    public async Task ExpirerLocalAsync()
    {
        await stockage.EffacerAsync();
        Changed?.Invoke();
    }
}

public class AuthTokenHandler(AuthSession session) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage requete, CancellationToken ct)
    {
        var jeton = await session.JetonAsync();
        if (jeton is not null) requete.Headers.Authorization = new("Bearer", jeton);
        var rep = await base.SendAsync(requete, ct);
        if (rep.StatusCode == System.Net.HttpStatusCode.Unauthorized && jeton is not null)
            await session.ExpirerLocalAsync();
        return rep;
    }
}

public class JwtAuthStateProvider : AuthenticationStateProvider, IDisposable
{
    static readonly AuthenticationState Anonyme = new(new ClaimsPrincipal(new ClaimsIdentity()));
    readonly AuthSession _session;

    public JwtAuthStateProvider(AuthSession session)
    {
        _session = session;
        _session.Changed += OnChanged;
    }

    void OnChanged() => NotifyAuthenticationStateChanged(ChargerAsync());

    public override Task<AuthenticationState> GetAuthenticationStateAsync() => ChargerAsync();

    async Task<AuthenticationState> ChargerAsync()
    {
        var jeton = await _session.JetonAsync();
        return jeton is null ? Anonyme : new AuthenticationState(new ClaimsPrincipal(JwtParser.CreerIdentite(jeton)));
    }

    public void Dispose() => _session.Changed -= OnChanged;
}

public static class JwtParser
{
    public static ClaimsIdentity CreerIdentite(string jwt)
    {
        var claims = new List<Claim>();
        try
        {
            var charge = jwt.Split('.')[1].Replace('-', '+').Replace('_', '/');
            charge = charge.PadRight(charge.Length + (4 - charge.Length % 4) % 4, '=');
            using var doc = JsonDocument.Parse(Convert.FromBase64String(charge));
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (p.Value.ValueKind == JsonValueKind.Array)
                    claims.AddRange(p.Value.EnumerateArray().Select(v => new Claim(p.Name, v.ToString())));
                else
                    claims.Add(new Claim(p.Name, p.Value.ToString()));
            }
        }
        catch { return new ClaimsIdentity(); }
        return new ClaimsIdentity(claims, "jwt", "name", "role");
    }
}
