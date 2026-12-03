using System.Text;

namespace MediaLib.Api.Services;

public static class AvatarSvg
{
    static readonly string[] Fonds = ["#c7b8ea", "#b8e0d2", "#f9d5a7", "#f4b6c2", "#b7d3f2", "#d9e8a8", "#f6c9e4", "#a8d8e8", "#e8c9a8", "#cdb4db", "#ffd6a5", "#b5ead7"];
    static readonly string[] Peaux = ["#f5d0b5", "#e8b48f", "#c68a62", "#8d5a3c", "#f1c9a5", "#a86e4a"];
    static readonly string[] Cheveux = ["#2b2118", "#5a3825", "#a0522d", "#d9a441", "#1d1d1f", "#7b3fa0"];
    static readonly string[] Hauts = ["#7a3e9d", "#67a33a", "#2f6fb5", "#d86a4a", "#2a2140", "#e0a030"];

    public static string Generer(int numero)
    {
        var n = (numero % 12 + 12) % 12;
        var fond = Fonds[n];
        var peau = Peaux[n % 6];
        var cheveux = Cheveux[(n * 5 + 1) % 6];
        var haut = Hauts[(n * 7 + 2) % 6];
        var style = n % 4;

        var sb = new StringBuilder();
        sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 120 120\" role=\"img\" aria-label=\"Avatar\">");
        sb.Append("<rect width=\"120\" height=\"120\" fill=\"").Append(fond).Append("\"/>");
        if (style == 1)
            sb.Append("<path d=\"M32 58 C26 22 50 14 62 15 C86 16 94 40 88 80 L78 80 L78 52 L42 52 L42 80 L32 80Z\" fill=\"").Append(cheveux).Append("\"/>");
        if (style == 2)
            sb.Append("<circle cx=\"60\" cy=\"15\" r=\"10\" fill=\"").Append(cheveux).Append("\"/>");
        sb.Append("<path d=\"M16 120 C16 92 38 84 60 84 C82 84 104 92 104 120Z\" fill=\"").Append(haut).Append("\"/>");
        sb.Append("<rect x=\"52\" y=\"68\" width=\"16\" height=\"20\" rx=\"6\" fill=\"").Append(peau).Append("\"/>");
        sb.Append("<ellipse cx=\"60\" cy=\"52\" rx=\"22\" ry=\"25\" fill=\"").Append(peau).Append("\"/>");

        switch (style)
        {
            case 0:
                sb.Append("<path d=\"M37 50 C35 28 50 20 62 21 C78 22 86 36 83 50 C78 40 70 36 60 36 C50 36 42 40 37 50Z\" fill=\"").Append(cheveux).Append("\"/>");
                break;
            case 1:
                sb.Append("<path d=\"M38 48 C40 30 52 24 62 25 C76 26 84 36 82 48 C74 38 54 36 38 48Z\" fill=\"").Append(cheveux).Append("\"/>");
                break;
            case 2:
                sb.Append("<path d=\"M37 50 C36 30 50 22 62 23 C78 24 85 38 83 50 C76 40 68 38 60 38 C50 38 42 42 37 50Z\" fill=\"").Append(cheveux).Append("\"/>");
                break;
            default:
                foreach (var (cx, cy, r) in new[] { (44, 32, 11), (58, 26, 12), (73, 31, 11), (80, 43, 8), (38, 44, 8) })
                    sb.Append("<circle cx=\"").Append(cx).Append("\" cy=\"").Append(cy).Append("\" r=\"").Append(r).Append("\" fill=\"").Append(cheveux).Append("\"/>");
                break;
        }

        sb.Append("<circle cx=\"51\" cy=\"54\" r=\"2.4\" fill=\"#2a2140\"/><circle cx=\"69\" cy=\"54\" r=\"2.4\" fill=\"#2a2140\"/>");
        sb.Append("<path d=\"M52 63 Q60 70 68 63\" stroke=\"#2a2140\" stroke-width=\"2.2\" fill=\"none\" stroke-linecap=\"round\"/>");
        sb.Append("<circle cx=\"44\" cy=\"62\" r=\"3.5\" fill=\"#f28b82\" fill-opacity=\".35\"/><circle cx=\"76\" cy=\"62\" r=\"3.5\" fill=\"#f28b82\" fill-opacity=\".35\"/>");
        if (n % 3 == 0)
            sb.Append("<g fill=\"none\" stroke=\"#2a2140\" stroke-width=\"1.8\"><circle cx=\"51\" cy=\"54\" r=\"7\"/><circle cx=\"69\" cy=\"54\" r=\"7\"/><path d=\"M58 54h4\"/></g>");
        sb.Append("</svg>");
        return sb.ToString();
    }
}
