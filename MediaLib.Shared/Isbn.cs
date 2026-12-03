using System.ComponentModel.DataAnnotations;

namespace MediaLib.Shared;

public static class IsbnHelper
{
    public static string Normaliser(string? s) =>
        new((s ?? "").Where(c => char.IsDigit(c) || c is 'X' or 'x').Select(char.ToUpperInvariant).ToArray());

    public static bool EstValide(string? s)
    {
        var n = Normaliser(s);
        return n.Length switch { 10 => Valide10(n), 13 => Valide13(n), _ => false };
    }

    static bool Valide10(string n)
    {
        var somme = 0;
        for (var i = 0; i < 10; i++)
        {
            int v;
            if (n[i] == 'X') { if (i != 9) return false; v = 10; }
            else v = n[i] - '0';
            somme += v * (10 - i);
        }
        return somme % 11 == 0;
    }

    static bool Valide13(string n)
    {
        if (n.Contains('X')) return false;
        var somme = 0;
        for (var i = 0; i < 13; i++) somme += (n[i] - '0') * (i % 2 == 0 ? 1 : 3);
        return somme % 10 == 0;
    }

    public static string CompleterIsbn13(string prefixe12)
    {
        var somme = 0;
        for (var i = 0; i < 12; i++) somme += (prefixe12[i] - '0') * (i % 2 == 0 ? 1 : 3);
        return prefixe12 + ((10 - somme % 10) % 10);
    }

    public static string? Suggestion(string? saisie)
    {
        var n = Normaliser(saisie);
        if (n.Length == 13 && n[..12].All(char.IsDigit)) return CompleterIsbn13(n[..12]);
        if (n.Length == 10 && n[..9].All(char.IsDigit))
        {
            var somme = 0;
            for (var i = 0; i < 9; i++) somme += (n[i] - '0') * (10 - i);
            var cle = (11 - somme % 11) % 11;
            return n[..9] + (cle == 10 ? "X" : cle.ToString());
        }
        return null;
    }
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class IsbnAttribute : ValidationAttribute
{
    public IsbnAttribute() : base("ISBN invalide.") { }

    protected override ValidationResult? IsValid(object? value, ValidationContext ctx)
    {
        if (value is null or "") return ValidationResult.Success;
        var texte = value as string;
        if (IsbnHelper.EstValide(texte)) return ValidationResult.Success;

        var suggestion = IsbnHelper.Suggestion(texte);
        var message = suggestion is null
            ? "ISBN invalide : 10 ou 13 caractères (chiffres ; un X est possible en dernière position d'un ISBN-10)."
            : $"ISBN invalide : la clé de contrôle est incorrecte. ISBN valide le plus proche : {suggestion}.";
        return new ValidationResult(message, ctx.MemberName is null ? null : [ctx.MemberName]);
    }
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class AnneePublicationAttribute : ValidationAttribute
{
    protected override ValidationResult? IsValid(object? value, ValidationContext ctx)
    {
        var max = DateTime.UtcNow.Year + 1;
        if (value is int annee && annee >= 1400 && annee <= max) return ValidationResult.Success;
        return new ValidationResult($"Année de publication invalide : entre 1400 et {max}.", ctx.MemberName is null ? null : [ctx.MemberName]);
    }
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class NumeroWhatsAppAttribute : ValidationAttribute
{
    protected override ValidationResult? IsValid(object? value, ValidationContext ctx)
    {
        if (value is null or "" || (value is string s && string.IsNullOrWhiteSpace(s))) return ValidationResult.Success;
        if (Telephone.TryNormaliser(value as string, out _, out var erreur)) return ValidationResult.Success;
        return new ValidationResult(erreur, ctx.MemberName is null ? null : [ctx.MemberName]);
    }
}
