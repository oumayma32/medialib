using System.ComponentModel.DataAnnotations;

namespace MediaLib.Shared;

public static class Roles
{
    public const string Membre = "Membre";
    public const string Bibliothecaire = "Bibliothecaire";
    public const string Admin = "Admin";
    public static readonly string[] Tous = [Membre, Bibliothecaire, Admin];
}

public static class ImageRefs
{
    public const int NombreAvatars = 12;
    public const string MotifCouverture = @"^(img:\d{1,9}|https?://\S+)?$";
    public const string MotifLibre = @"^(avatar:\d{1,2}|img:\d{1,9}|https?://\S+)?$";
    public const string MotifUtilisateur = @"^(avatar:\d{1,2}|img:\d{1,9})?$";
}

public static class Noms
{
    public const string Motif60 = @"^\p{L}[\p{L}'’ .\-]{0,59}$";
    public const string Motif80 = @"^\p{L}[\p{L}'’ .\-]{0,79}$";
}

public static class Regles
{
    public const int DureeEmpruntJours = 21;
    public const int MaxEmpruntsEnCours = 5;
}

public record LivreDto(
    int Id, string Titre, string Isbn, string? Resume, int AnneePublication,
    int NombreExemplaires, int NombreDisponibles, string? CouvertureUrl,
    int AuteurId, string AuteurNom, int CategorieId, string CategorieLibelle,
    double? NoteMoyenne, int NombreAvis, DateTime DateAjout, int PrixMillimes);

public class LivreEditDto
{
    [Required(ErrorMessage = "Le titre est obligatoire.")]
    [StringLength(200, ErrorMessage = "200 caractères maximum.")]
    public string Titre { get; set; } = "";

    [Required(ErrorMessage = "L'ISBN est obligatoire.")]
    [Isbn]
    public string Isbn { get; set; } = "";

    [StringLength(2000, ErrorMessage = "2000 caractères maximum.")]
    public string? Resume { get; set; }

    [AnneePublication]
    public int AnneePublication { get; set; } = DateTime.Now.Year;

    [Range(0, 500_000, ErrorMessage = "Le prix doit être compris entre 0 et 500 TND.")]
    public int PrixMillimes { get; set; }

    [Range(1, 1000, ErrorMessage = "Entre 1 et 1000 exemplaires.")]
    public int NombreExemplaires { get; set; } = 1;

    [RegularExpression(ImageRefs.MotifCouverture, ErrorMessage = "Image invalide.")]
    public string? CouvertureUrl { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Choisissez un auteur.")]
    public int AuteurId { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Choisissez une catégorie.")]
    public int CategorieId { get; set; }
}

public class LivreFiltre
{
    public string? Recherche { get; set; }
    public int? CategorieId { get; set; }
    public string Tri { get; set; } = "pertinence";
    public bool Desc { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 12;

    public string ToQueryString()
    {
        var p = new List<string>();
        if (!string.IsNullOrWhiteSpace(Recherche)) p.Add($"recherche={Uri.EscapeDataString(Recherche.Trim())}");
        if (CategorieId is int c) p.Add($"categorieId={c}");
        p.Add($"tri={Tri}");
        p.Add($"desc={Desc.ToString().ToLowerInvariant()}");
        p.Add($"page={Page}");
        p.Add($"pageSize={PageSize}");
        return string.Join('&', p);
    }
}

public record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

public record AuteurDto(int Id, string Nom, string Prenom, string? Biographie, int NombreLivres, string? ImageRef);

public class AuteurEditDto
{
    [Required(ErrorMessage = "Le nom est obligatoire.")][StringLength(80)]
    [RegularExpression(Noms.Motif80, ErrorMessage = "Nom invalide : lettres, espaces, apostrophes et tirets uniquement.")]
    public string Nom { get; set; } = "";
    [Required(ErrorMessage = "Le prénom est obligatoire.")][StringLength(80)]
    [RegularExpression(Noms.Motif80, ErrorMessage = "Prénom invalide : lettres, espaces, apostrophes et tirets uniquement.")]
    public string Prenom { get; set; } = "";
    [StringLength(4000)] public string? Biographie { get; set; }
    [RegularExpression(ImageRefs.MotifLibre, ErrorMessage = "Image invalide.")] public string? ImageRef { get; set; }
}

public record CategorieDto(int Id, string Libelle, int NombreLivres, string? ImageRef);

public class CategorieEditDto
{
    [Required(ErrorMessage = "Le libellé est obligatoire.")][StringLength(80)] public string Libelle { get; set; } = "";
    [RegularExpression(ImageRefs.MotifLibre, ErrorMessage = "Image invalide.")] public string? ImageRef { get; set; }
}

public record EmpruntDto(
    int Id, int LivreId, string LivreTitre, string UtilisateurId, string UtilisateurNom,
    DateTime DateEmprunt, DateTime DateRetourPrevue, DateTime? DateRetourEffective, bool EnRetard,
    int PrixMillimes, int PenaliteMillimes, string? CouvertureUrl = null);

public class EmpruntCreateDto
{
    [Range(1, int.MaxValue, ErrorMessage = "Livre invalide.")]
    public int LivreId { get; set; }
}

public record AvisDto(int Id, int LivreId, string UtilisateurNom, int Note, string? Commentaire, DateTime Date, string? AvatarRef);

public class AvisCreateDto
{
    [Range(1, 5, ErrorMessage = "La note doit être comprise entre 1 et 5.")]
    public int Note { get; set; } = 5;
    [StringLength(1000, ErrorMessage = "1000 caractères maximum.")]
    public string? Commentaire { get; set; }
}

public class InscriptionDto : IValidatableObject
{
    [Required(ErrorMessage = "L'e-mail est obligatoire.")][EmailAddress(ErrorMessage = "E-mail invalide.")]
    [StringLength(254, ErrorMessage = "254 caractères maximum.")]
    public string Email { get; set; } = "";
    [Required(ErrorMessage = "Le mot de passe est obligatoire.")]
    [MinLength(8, ErrorMessage = "8 caractères minimum.")]
    [MaxLength(100, ErrorMessage = "100 caractères maximum.")]
    public string MotDePasse { get; set; } = "";
    [Required(ErrorMessage = "Le nom est obligatoire.")][StringLength(60)]
    [RegularExpression(Noms.Motif60, ErrorMessage = "Nom invalide : lettres, espaces, apostrophes et tirets uniquement.")]
    public string Nom { get; set; } = "";
    [Required(ErrorMessage = "Le prénom est obligatoire.")][StringLength(60)]
    [RegularExpression(Noms.Motif60, ErrorMessage = "Prénom invalide : lettres, espaces, apostrophes et tirets uniquement.")]
    public string Prenom { get; set; } = "";
    [RegularExpression(ImageRefs.MotifUtilisateur, ErrorMessage = "Avatar invalide.")] public string? AvatarRef { get; set; }
    [NumeroWhatsApp] public string? Telephone { get; set; }
    public bool WhatsAppActif { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (WhatsAppActif && string.IsNullOrWhiteSpace(Telephone))
            yield return new ValidationResult("Saisissez un numéro pour activer WhatsApp.", [nameof(Telephone)]);
    }
}

public class ConnexionDto
{
    [Required(ErrorMessage = "L'e-mail est obligatoire.")][EmailAddress(ErrorMessage = "E-mail invalide.")]
    public string Email { get; set; } = "";
    [Required(ErrorMessage = "Le mot de passe est obligatoire.")]
    public string MotDePasse { get; set; } = "";
}

public class RefreshDto
{
    [Required] public string RefreshToken { get; set; } = "";
}

public record AuthResponse(string AccessToken, string RefreshToken, DateTimeOffset ExpireLe);

public record ProfilDto(string Id, string Email, string Nom, string Prenom, DateTime DateInscription, IReadOnlyList<string> Roles, string? AvatarRef, string? Telephone, bool WhatsAppActif);

public class ProfilEditDto : IValidatableObject
{
    [Required(ErrorMessage = "Le nom est obligatoire.")][StringLength(60)]
    [RegularExpression(Noms.Motif60, ErrorMessage = "Nom invalide : lettres, espaces, apostrophes et tirets uniquement.")]
    public string Nom { get; set; } = "";
    [Required(ErrorMessage = "Le prénom est obligatoire.")][StringLength(60)]
    [RegularExpression(Noms.Motif60, ErrorMessage = "Prénom invalide : lettres, espaces, apostrophes et tirets uniquement.")]
    public string Prenom { get; set; } = "";
    [RegularExpression(ImageRefs.MotifUtilisateur, ErrorMessage = "Avatar invalide.")] public string? AvatarRef { get; set; }
    [NumeroWhatsApp] public string? Telephone { get; set; }
    public bool WhatsAppActif { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (WhatsAppActif && string.IsNullOrWhiteSpace(Telephone))
            yield return new ValidationResult("Saisissez un numéro pour activer WhatsApp.", [nameof(Telephone)]);
    }
}

public record UtilisateurAdminDto(string Id, string Email, string Nom, string Prenom, IReadOnlyList<string> Roles, bool Actif, string? AvatarRef);

public class ChangerRoleDto
{
    [Required] public string Role { get; set; } = "";
}

public class StatutDto
{
    public bool Actif { get; set; }
}

public record StatItem(string Libelle, int Valeur);

public record StatsDto(
    int TotalLivres, int TotalExemplaires, int TotalMembres, int EmpruntsEnCours, int EmpruntsEnRetard,
    IReadOnlyList<StatItem> TopLivres, IReadOnlyList<StatItem> EmpruntsParMois, IReadOnlyList<StatItem> LivresParCategorie);

public class ChatMessageDto
{
    [Required]
    [RegularExpression("^(user|assistant)$", ErrorMessage = "Rôle invalide.")]
    public string Role { get; set; } = "user";

    [Required]
    [StringLength(2000, ErrorMessage = "2000 caractères maximum.")]
    public string Content { get; set; } = "";
}

public class AssistantRequest
{
    [Required]
    [MinLength(1, ErrorMessage = "Message manquant.")]
    [MaxLength(30, ErrorMessage = "Conversation trop longue.")]
    public List<ChatMessageDto> Messages { get; set; } = [];
    public int? LivreContexteId { get; set; }
}

public record ActionProposeDto(string Id, string Agent, string Titre, string Details);

public record EtapeAgentDto(string Agent, string Outil, string Resume, bool Succes, int DureeMs);
public record MessageHistoriqueDto(string Role, string Contenu, IReadOnlyList<LivreDto> Livres, IReadOnlyList<EtapeAgentDto> Etapes);
public record AgentReponse(
    string Reponse, IReadOnlyList<LivreDto> Livres, IReadOnlyList<ActionProposeDto> Actions,
    IReadOnlyList<EtapeAgentDto> Etapes, string Mode);

public record ConfirmationResultat(bool Succes, string Message);

public record AgentInfoDto(string Nom, string Description, IReadOnlyList<string> Outils, bool Accessible);

public record AgentsStatutDto(string Mode, string Modele, bool LlmDisponible, string WhatsAppMode, IReadOnlyList<AgentInfoDto> Agents);

public record TraceAgentDto(int Id, DateTime Date, string Utilisateur, string Agent, string Outil, string Entree, string Sortie, bool Succes, int DureeMs);

public record NotificationDto(
    int Id, string Type, string Destinataire, string Contenu, string Statut, DateTime PlanifieeLe,
    DateTime? EnvoyeeLe, string? Erreur, int Tentatives);

public record PlanificationResultat(int Nombre, IReadOnlyList<NotificationDto> Notifications);

public record ImageUploadResult(string Ref);

public record ModeleDto(string Nom, string Corps, string Usage);
