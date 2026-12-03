using System.ComponentModel.DataAnnotations;
using System.Security.Claims;

namespace MediaLib.Api.Services;

public enum ErreurType { Aucune, Invalide, NonAuthentifie, Interdit, Introuvable, Conflit }

public record Resultat<T>(T? Valeur, ErreurType Type = ErreurType.Aucune, string? Message = null)
{
    public bool Succes => Type == ErreurType.Aucune;
    public static Resultat<T> Ok(T valeur) => new(valeur);
    public static Resultat<T> Echec(ErreurType type, string message) => new(default, type, message);
}

public static class Policies
{
    public const string PeutGererCatalogue = "PeutGererCatalogue";
    public const string PeutEmprunter = "PeutEmprunter";
    public const string PeutEmprunterLivre = "PeutEmprunterLivre";
    public const string EstAdmin = "EstAdmin";
}

public static class HttpExtensions
{
    public static IResult ToHttp<T>(this Resultat<T> r, Func<T, IResult>? ok = null) => r.Type switch
    {
        ErreurType.Aucune => ok is null ? (IResult)TypedResults.Ok(r.Valeur) : ok(r.Valeur!),
        ErreurType.Invalide => TypedResults.Problem(detail: r.Message, statusCode: 400, title: "Requête invalide"),
        ErreurType.NonAuthentifie => TypedResults.Problem(detail: r.Message, statusCode: 401, title: "Non authentifié"),
        ErreurType.Interdit => TypedResults.Problem(detail: r.Message, statusCode: 403, title: "Accès interdit"),
        ErreurType.Introuvable => TypedResults.Problem(detail: r.Message, statusCode: 404, title: "Ressource introuvable"),
        _ => TypedResults.Problem(detail: r.Message, statusCode: 409, title: "Conflit avec l'état actuel"),
    };

    public static string? UserId(this ClaimsPrincipal u) => u.FindFirst("sub")?.Value;

    public static RouteHandlerBuilder Valide<T>(this RouteHandlerBuilder builder) where T : class =>
        builder.AddEndpointFilter(async (ctx, next) =>
        {
            var dto = ctx.Arguments.OfType<T>().FirstOrDefault();
            if (dto is null)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["corps"] = ["Corps de requête manquant ou invalide."] });

            var erreurs = new List<ValidationResult>();
            if (!Validator.TryValidateObject(dto, new ValidationContext(dto), erreurs, validateAllProperties: true))
            {
                var dico = erreurs
                    .SelectMany(e => (e.MemberNames.Any() ? e.MemberNames : new[] { "" })
                        .Select(m => (Membre: m, Message: e.ErrorMessage ?? "Valeur invalide.")))
                    .GroupBy(x => x.Membre)
                    .ToDictionary(g => g.Key, g => g.Select(x => x.Message).ToArray());
                return Results.ValidationProblem(dico);
            }
            return await next(ctx);
        });
}
