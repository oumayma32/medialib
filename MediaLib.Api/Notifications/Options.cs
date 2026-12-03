namespace MediaLib.Api.Notifications;

public class WhatsAppOptions
{
    public string Mode { get; set; } = "Simulation";
    public string BaseUrl { get; set; } = "https://graph.facebook.com";
    public string ApiVersion { get; set; } = "v21.0";
    public string PhoneNumberId { get; set; } = "";
    public string Token { get; set; } = "";
    public string Langue { get; set; } = "fr";
    public bool EnvoiTexte { get; set; }
}

public class NotificationsOptions
{
    public bool ServiceActif { get; set; } = true;
    public string FuseauHoraire { get; set; } = "Africa/Tunis";
    public int HeureDebutEnvoi { get; set; } = 8;
    public int HeureFinEnvoi { get; set; } = 20;
    public int HeureBriefing { get; set; } = 8;
    public int IntervalleEnvoiSecondes { get; set; } = 15;
    public int IntervalleRappelsMinutes { get; set; } = 15;
    public int PerteJours { get; set; } = 30;
}

public class TarifsOptions
{
    public int PenaliteParJourMillimes { get; set; } = 200;
}
