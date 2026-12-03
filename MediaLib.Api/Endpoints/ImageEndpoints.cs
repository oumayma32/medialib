using MediaLib.Api.Data;
using MediaLib.Api.Models;
using MediaLib.Api.Services;
using MediaLib.Shared;
using Microsoft.EntityFrameworkCore;

namespace MediaLib.Api.Endpoints;

public static class ImageEndpoints
{
    const int TailleMax = 2_000_000;
    const int MaxParUtilisateur = 40;

    public static void MapImages(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api").WithTags("Images");

        g.MapPost("/images", async (IFormFile fichier, HttpContext ctx, AppDbContext db, TimeProvider time) =>
            {
                if (fichier.Length == 0 || fichier.Length > TailleMax)
                    return Results.Problem(detail: "Image vide ou supérieure à 2 Mo.", statusCode: 400, title: "Fichier invalide");

                using var flux = new MemoryStream();
                await fichier.CopyToAsync(flux);
                var octets = flux.ToArray();

                var mime = Detecter(octets);
                if (mime is null)
                    return Results.Problem(detail: "Format non pris en charge (PNG, JPEG, WebP ou GIF).", statusCode: 400, title: "Fichier invalide");

                var userId = ctx.User.UserId()!;
                if (await db.Images.CountAsync(i => i.ProprietaireId == userId) >= MaxParUtilisateur)
                    return Results.Problem(detail: "Nombre maximal d'images atteint.", statusCode: 409, title: "Quota dépassé");

                var image = new Image { Contenu = octets, TypeMime = mime, ProprietaireId = userId, CreeLe = time.GetUtcNow().UtcDateTime };
                db.Images.Add(image);
                await db.SaveChangesAsync();
                return Results.Ok(new ImageUploadResult($"img:{image.Id}"));
            })
            .RequireAuthorization().DisableAntiforgery().RequireRateLimiting("upload")
            .WithName("TeleverserImage").WithSummary("Téléverser une image (PNG, JPEG, WebP, GIF, 2 Mo maximum)")
            .Produces<ImageUploadResult>().ProducesProblem(400).ProducesProblem(401).ProducesProblem(409).ProducesProblem(429);

        g.MapGet("/images/{id:int}", async (int id, HttpContext ctx, AppDbContext db) =>
            {
                var image = await db.Images.AsNoTracking().Where(i => i.Id == id)
                    .Select(i => new { i.Contenu, i.TypeMime }).FirstOrDefaultAsync();
                if (image is null) return Results.NotFound();
                ctx.Response.Headers.CacheControl = "public,max-age=86400,immutable";
                ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
                ctx.Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
                return Results.File(image.Contenu, image.TypeMime);
            })
            .WithName("ObtenirImage").WithSummary("Image téléversée").Produces(200).ProducesProblem(404);

        g.MapGet("/avatars/{numero:int}", (int numero, HttpContext ctx) =>
            {
                if (numero < 0 || numero >= ImageRefs.NombreAvatars) return Results.NotFound();
                ctx.Response.Headers.CacheControl = "public,max-age=86400";
                return Results.Text(AvatarSvg.Generer(numero), "image/svg+xml; charset=utf-8");
            })
            .WithName("AvatarPredefini").WithSummary("Avatar prédéfini (12 modèles, SVG)")
            .Produces(200, contentType: "image/svg+xml").ProducesProblem(404);
    }

    static string? Detecter(byte[] b)
    {
        if (b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return "image/png";
        if (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "image/jpeg";
        if (b.Length > 6 && b[0] == 0x47 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x38) return "image/gif";
        if (b.Length > 12 && b[0] == 0x52 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x46 && b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50) return "image/webp";
        return null;
    }
}
