namespace MediaLib.Api.Models;

public class MessageAgent
{
    public int Id { get; set; }
    public string UtilisateurId { get; set; } = "";
    public DateTime Date { get; set; }
    public string Role { get; set; } = "user";
    public string Contenu { get; set; } = "";
    public string? DonneesJson { get; set; }
}