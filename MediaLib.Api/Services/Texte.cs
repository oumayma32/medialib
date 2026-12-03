using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using MediaLib.Api.Data;
using MediaLib.Shared;

namespace MediaLib.Api.Services;

public static class Texte
{
    public static string Normaliser(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var d = s.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}

public static class Recherche
{
    static readonly HashSet<string> Vides =
        ["le", "la", "les", "l", "un", "une", "des", "de", "du", "d", "et", "en", "au", "aux", "a", "sur", "dans", "par", "pour"];

    public static List<string> Tokens(string? texte)
    {
        var tous = Texte.Normaliser(texte).Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct().ToList();
        var utiles = tous.Where(t => !Vides.Contains(t)).ToList();
        return utiles.Count > 0 ? utiles : tous;
    }

    public static int Distance(string a, string b)
    {
        var prec = new int[b.Length + 1];
        var cour = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prec[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            cour[0] = i;
            for (var j = 1; j <= b.Length; j++)
                cour[j] = Math.Min(Math.Min(cour[j - 1] + 1, prec[j] + 1), prec[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prec, cour) = (cour, prec);
        }
        return prec[b.Length];
    }

    public static int ScoreMot(string token, string[] mots)
    {
        var meilleur = 0;
        foreach (var m in mots)
        {
            if (m == token) return 4;
            if (m.StartsWith(token, StringComparison.Ordinal)) meilleur = Math.Max(meilleur, 3);
            else if (token.Length >= 3 && m.Contains(token, StringComparison.Ordinal)) meilleur = Math.Max(meilleur, 2);
            else if (token.Length >= 4 && Distance(token, m) <= (token.Length >= 7 ? 2 : 1)) meilleur = Math.Max(meilleur, 1);
        }
        return meilleur;
    }

    public static (int Score, int Trouves) Score(IReadOnlyList<string> tokens, string titreNorm, string auteurNorm)
    {
        var mt = titreNorm.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var ma = auteurNorm.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var score = 0;
        var trouves = 0;
        foreach (var t in tokens)
        {
            var s = Math.Max(ScoreMot(t, mt) * 2, ScoreMot(t, ma));
            if (s > 0) { trouves++; score += s; }
        }
        return (score, trouves);
    }
}

public static class ValidationImages
{
    public static async Task<bool> ValiderAsync(AppDbContext db, string? valeur, bool avatars, bool externe, bool images = true, string? proprietaire = null)
    {
        if (string.IsNullOrWhiteSpace(valeur)) return true;
        if (valeur.StartsWith("avatar:", StringComparison.Ordinal))
            return avatars && int.TryParse(valeur[7..], out var n) && n >= 0 && n < ImageRefs.NombreAvatars;
        if (valeur.StartsWith("img:", StringComparison.Ordinal))
        {
            if (!images || !int.TryParse(valeur[4..], out var id)) return false;
            return await db.Images.AnyAsync(i => i.Id == id && (proprietaire == null || i.ProprietaireId == proprietaire));
        }
        return externe && Uri.TryCreate(valeur, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp);
    }
}
