using System.Security;
using System.Text;

namespace MediaLib.Api.Services;

public static class CouvertureSvg
{
    static readonly (string Fonce, string Clair)[] Palettes =
    [
        ("#3b1470", "#a855f7"), ("#0f4c5c", "#2dd4bf"), ("#7c2d12", "#fb923c"),
        ("#14532d", "#86efac"), ("#831843", "#f472b6"), ("#1e3a8a", "#93c5fd"),
    ];

    public static string Generer(int id, int categorieId, string titre, string auteur, int annee)
    {
        var (fonce, clair) = Palettes[Math.Abs(categorieId) % Palettes.Length];
        var lignes = Couper(titre, 13, 5);
        var taille = lignes.Count <= 2 ? 34 : lignes.Count == 3 ? 30 : 26;
        var pas = taille + 8;
        var debut = 200 - (lignes.Count - 1) * pas / 2;

        var sb = new StringBuilder();
        sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 300 450\" role=\"img\" aria-label=\"")
          .Append(Esc(titre)).Append("\">");
        sb.Append("<defs><linearGradient id=\"g\" x1=\"0\" y1=\"0\" x2=\"1\" y2=\"1\">")
          .Append("<stop offset=\"0\" stop-color=\"").Append(fonce).Append("\"/>")
          .Append("<stop offset=\"1\" stop-color=\"").Append(clair).Append("\"/></linearGradient></defs>");
        sb.Append("<rect width=\"300\" height=\"450\" fill=\"url(#g)\"/>");

        switch (Math.Abs(id) % 3)
        {
            case 0:
                sb.Append("<circle cx=\"255\" cy=\"60\" r=\"95\" fill=\"#fff\" fill-opacity=\".10\"/>")
                  .Append("<circle cx=\"30\" cy=\"400\" r=\"125\" fill=\"#fff\" fill-opacity=\".08\"/>");
                break;
            case 1:
                for (var i = 0; i < 9; i++)
                    sb.Append("<path d=\"M").Append(-60 + i * 50).Append(" 450 L").Append(140 + i * 50)
                      .Append(" 0\" stroke=\"#fff\" stroke-opacity=\".08\" stroke-width=\"18\"/>");
                break;
            default:
                for (var i = 0; i < 4; i++)
                {
                    var y = 330 + i * 28;
                    sb.Append("<path d=\"M0 ").Append(y).Append(" Q75 ").Append(y - 34).Append(" 150 ").Append(y)
                      .Append(" T300 ").Append(y).Append(" V450 H0Z\" fill=\"#fff\" fill-opacity=\".07\"/>");
                }
                break;
        }

        sb.Append("<rect x=\"14\" y=\"14\" width=\"272\" height=\"422\" rx=\"6\" fill=\"none\" stroke=\"#fff\" stroke-opacity=\".35\"/>");
        sb.Append("<text x=\"150\" y=\"48\" text-anchor=\"middle\" font-family=\"Segoe UI, Arial, sans-serif\" font-size=\"11\" letter-spacing=\"4\" fill=\"#fff\" fill-opacity=\".75\">MEDIALIB</text>");

        for (var i = 0; i < lignes.Count; i++)
            sb.Append("<text x=\"150\" y=\"").Append(debut + i * pas)
              .Append("\" text-anchor=\"middle\" font-family=\"Georgia, serif\" font-weight=\"700\" font-size=\"").Append(taille)
              .Append("\" fill=\"#fff\">").Append(Esc(lignes[i])).Append("</text>");

        sb.Append("<rect x=\"125\" y=\"").Append(debut + (lignes.Count - 1) * pas + 28)
          .Append("\" width=\"50\" height=\"3\" rx=\"1.5\" fill=\"#fff\" fill-opacity=\".8\"/>");
        sb.Append("<text x=\"150\" y=\"392\" text-anchor=\"middle\" font-family=\"Segoe UI, Arial, sans-serif\" font-size=\"15\" letter-spacing=\"1.5\" fill=\"#fff\">")
          .Append(Esc(Tronquer(auteur.ToUpperInvariant(), 26))).Append("</text>");
        sb.Append("<text x=\"150\" y=\"418\" text-anchor=\"middle\" font-family=\"Segoe UI, Arial, sans-serif\" font-size=\"12\" fill=\"#fff\" fill-opacity=\".7\">")
          .Append(annee).Append("</text>");
        sb.Append("</svg>");
        return sb.ToString();
    }

    static string Esc(string s) => SecurityElement.Escape(s) ?? "";

    static string Tronquer(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    static List<string> Couper(string texte, int max, int maxLignes)
    {
        var lignes = new List<string>();
        var courante = "";
        foreach (var mot in texte.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (courante.Length > 0 && courante.Length + 1 + mot.Length > max)
            {
                lignes.Add(courante);
                courante = mot;
            }
            else courante = courante.Length == 0 ? mot : courante + " " + mot;
        }
        if (courante.Length > 0) lignes.Add(courante);
        if (lignes.Count > maxLignes)
        {
            lignes = lignes.Take(maxLignes).ToList();
            lignes[^1] = lignes[^1] + "…";
        }
        return lignes.Select(l => Tronquer(l, 16)).ToList();
    }
}
