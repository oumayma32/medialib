using System.Globalization;

namespace MediaLib.Shared;

public static class Telephone
{
    public static bool TryNormaliser(string? saisie, out string e164, out string? erreur)
    {
        e164 = "";
        erreur = null;
        if (string.IsNullOrWhiteSpace(saisie)) { erreur = "Numéro manquant."; return false; }
        if (saisie.Any(c => !(char.IsDigit(c) || c is '+' or ' ' or '-' or '.' or '(' or ')')))
        {
            erreur = "Le numéro ne doit contenir que des chiffres (espaces, tirets et + autorisés).";
            return false;
        }

        var brut = new string(saisie.Where(c => char.IsDigit(c) || c == '+').ToArray());
        if (brut.Count(c => c == '+') > 1 || (brut.Contains('+') && !brut.StartsWith('+')))
        {
            erreur = "Format invalide : le + doit être placé au début.";
            return false;
        }

        string chiffres;
        if (brut.StartsWith('+')) chiffres = brut[1..];
        else if (brut.StartsWith("00")) chiffres = brut[2..];
        else if (brut.Length == 8) chiffres = "216" + brut;
        else chiffres = brut;

        if (chiffres.Length < 8 || chiffres.Length > 15 || chiffres[0] == '0')
        {
            erreur = "Numéro invalide : 8 à 15 chiffres, indicatif du pays inclus (ex. +216 22 123 456).";
            return false;
        }

        if (chiffres.StartsWith("216", StringComparison.Ordinal))
        {
            var local = chiffres[3..];
            if (local.Length != 8) { erreur = "Un numéro tunisien comporte 8 chiffres après +216."; return false; }
            if ("2459".IndexOf(local[0]) < 0)
            {
                erreur = "Numéro tunisien non mobile : WhatsApp exige un mobile (commençant par 2, 4, 5 ou 9).";
                return false;
            }
        }

        e164 = "+" + chiffres;
        return true;
    }

    public static string Masquer(string? e164)
    {
        if (string.IsNullOrEmpty(e164) || e164.Length < 7) return "••••";
        return e164[..4] + " •• ••• " + e164[^3..];
    }
}

public static class Argent
{
    public static string Format(int millimes) =>
        (millimes / 1000m).ToString("0.000", CultureInfo.InvariantCulture).Replace('.', ',') + " TND";

    public static string Prix(int millimes) => millimes <= 0 ? "gratuit" : Format(millimes);
}
