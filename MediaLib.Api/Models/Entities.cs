using Microsoft.AspNetCore.Identity;

namespace MediaLib.Api.Models;

public class Utilisateur : IdentityUser
{
    public string Nom { get; set; } = "";
    public string Prenom { get; set; } = "";
    public string? AvatarRef { get; set; }
    public string? Telephone { get; set; }
    public bool WhatsAppActif { get; set; }
    public DateTime DateInscription { get; set; } = DateTime.UtcNow;
    public List<Emprunt> Emprunts { get; set; } = [];
}

public class Auteur
{
    public int Id { get; set; }
    public string Nom { get; set; } = "";
    public string Prenom { get; set; } = "";
    public string? Biographie { get; set; }
    public string? ImageRef { get; set; }
    public string NomNorm { get; set; } = "";
    public List<Livre> Livres { get; set; } = [];
}

public class Categorie
{
    public int Id { get; set; }
    public string Libelle { get; set; } = "";
    public string? ImageRef { get; set; }
    public string LibelleNorm { get; set; } = "";
    public List<Livre> Livres { get; set; } = [];
}

public class Livre
{
    public int Id { get; set; }
    public string Titre { get; set; } = "";
    public string TitreNorm { get; set; } = "";
    public int PrixMillimes { get; set; }
    public string Isbn { get; set; } = "";
    public string? Resume { get; set; }
    public int AnneePublication { get; set; }
    public int NombreExemplaires { get; set; }
    public int NombreDisponibles { get; set; }
    public string? CouvertureUrl { get; set; }
    public DateTime DateAjout { get; set; } = DateTime.UtcNow;

    public int AuteurId { get; set; }
    public Auteur Auteur { get; set; } = null!;
    public int CategorieId { get; set; }
    public Categorie Categorie { get; set; } = null!;

    public List<Emprunt> Emprunts { get; set; } = [];
    public List<Avis> Avis { get; set; } = [];
}

public class Emprunt
{
    public int Id { get; set; }
    public int LivreId { get; set; }
    public Livre Livre { get; set; } = null!;
    public string UtilisateurId { get; set; } = "";
    public Utilisateur Utilisateur { get; set; } = null!;
    public DateTime DateEmprunt { get; set; }
    public DateTime DateRetourPrevue { get; set; }
    public DateTime? DateRetourEffective { get; set; }
    public int PrixMillimes { get; set; }
    public int? PenaliteMillimes { get; set; }
}

public class Avis
{
    public int Id { get; set; }
    public int LivreId { get; set; }
    public Livre Livre { get; set; } = null!;
    public string UtilisateurId { get; set; } = "";
    public Utilisateur Utilisateur { get; set; } = null!;
    public int Note { get; set; }
    public string? Commentaire { get; set; }
    public DateTime Date { get; set; }
}

public class RefreshToken
{
    public int Id { get; set; }
    public string TokenHash { get; set; } = "";
    public string UtilisateurId { get; set; } = "";
    public DateTime CreeLe { get; set; }
    public DateTime ExpireLe { get; set; }
    public DateTime? RevoqueLe { get; set; }
}

public class Image
{
    public int Id { get; set; }
    public byte[] Contenu { get; set; } = [];
    public string TypeMime { get; set; } = "";
    public string ProprietaireId { get; set; } = "";
    public DateTime CreeLe { get; set; }
}

public enum StatutNotification { Planifiee = 0, Envoyee = 1, Simulee = 2, Echec = 3, Annulee = 4 }

public class Notification
{
    public int Id { get; set; }
    public string? UtilisateurId { get; set; }
    public string Destinataire { get; set; } = "";
    public string Type { get; set; } = "";
    public string Modele { get; set; } = "";
    public string ParametresJson { get; set; } = "[]";
    public string Contenu { get; set; } = "";
    public StatutNotification Statut { get; set; }
    public string Cle { get; set; } = "";
    public bool Proactive { get; set; }
    public DateTime PlanifieeLe { get; set; }
    public DateTime? EnvoyeeLe { get; set; }
    public int Tentatives { get; set; }
    public string? Erreur { get; set; }
    public string? FournisseurId { get; set; }
}

public class TraceAgent
{
    public int Id { get; set; }
    public DateTime Date { get; set; }
    public string? UtilisateurId { get; set; }
    public string Agent { get; set; } = "";
    public string Outil { get; set; } = "";
    public string Entree { get; set; } = "";
    public string Sortie { get; set; } = "";
    public bool Succes { get; set; }
    public int DureeMs { get; set; }
}

public enum StatutAction { EnAttente = 0, Confirmee = 1, Annulee = 2, Expiree = 3, Echec = 4 }

public class ActionAgent
{
    public string Id { get; set; } = "";
    public string UtilisateurId { get; set; } = "";
    public string Agent { get; set; } = "";
    public string Outil { get; set; } = "";
    public string ArgumentsJson { get; set; } = "{}";
    public string Titre { get; set; } = "";
    public string Details { get; set; } = "";
    public DateTime CreeLe { get; set; }
    public DateTime ExpireLe { get; set; }
    public StatutAction Statut { get; set; }
}
