using MediaLib.Api.Models;
using MediaLib.Api.Notifications;
using MediaLib.Api.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace MediaLib.Tests;

public sealed class SenderEchec : INotificationSender
{
    public bool EstSimulation => false;
    public Task<EnvoiResultat> EnvoyerAsync(Notification notification, CancellationToken ct) =>
        Task.FromResult(new EnvoiResultat(false, null, "Réseau indisponible"));
}

public class NotificationTests
{
    static NotificationService Notif(Fixture f) =>
        new(f.Db, f.Temps, Options.Create(new NotificationsOptions()), NullLogger<NotificationService>.Instance);

    static PlanificateurNotifications Planificateur(Fixture f, NotificationService n) =>
        new(f.Db, n, Options.Create(new NotificationsOptions()), Options.Create(new TarifsOptions()));

    static DistributeurNotifications Distributeur(Fixture f, NotificationService n, INotificationSender? sender = null) =>
        new(f.Db, sender ?? new SimulationSender(NullLogger<SimulationSender>.Instance), f.Temps, Options.Create(new NotificationsOptions()), n);

    static void ActiverWhatsApp(Fixture f, string userId, string telephone)
    {
        var u = f.Db.Users.Find(userId)!;
        u.Telephone = telephone;
        u.WhatsAppActif = true;
        f.Db.SaveChanges();
    }

    [Fact]
    public async Task Emprunt_envoie_un_message_avec_le_prix_et_la_date_limite()
    {
        using var f = new Fixture();
        var livre = f.AjouterLivre();
        livre.PrixMillimes = 1500;
        f.Db.SaveChanges();
        ActiverWhatsApp(f, "u1", "+21622123456");
        var service = new EmpruntService(f.Db, f.Temps, Notif(f));

        var r = await service.EmprunterAsync("u1", livre.Id);

        Assert.True(r.Succes);
        var n = Assert.Single(f.Db.Notifications.ToList());
        Assert.Equal("+21622123456", n.Destinataire);
        Assert.Contains("1,500 TND", n.Contenu);
        Assert.Contains("11/12/2026", n.Contenu);
        Assert.Equal(StatutNotification.Planifiee, n.Statut);
    }

    [Fact]
    public async Task Sans_whatsapp_aucun_message_n_est_cree()
    {
        using var f = new Fixture();
        var service = new EmpruntService(f.Db, f.Temps, Notif(f));

        await service.EmprunterAsync("u1", f.AjouterLivre().Id);

        Assert.Empty(f.Db.Notifications);
    }

    [Fact]
    public async Task Retour_en_retard_notifie_le_membre_avec_la_penalite()
    {
        using var f = new Fixture();
        ActiverWhatsApp(f, "u1", "+21622123456");
        var service = new EmpruntService(f.Db, f.Temps, Notif(f));
        var emprunt = (await service.EmprunterAsync("u1", f.AjouterLivre().Id)).Valeur!;
        f.Temps.Advance(TimeSpan.FromDays(24));

        var retour = await service.RetournerAsync(emprunt.Id);

        Assert.Equal(600, retour.Valeur!.PenaliteMillimes);
        var message = f.Db.Notifications.Single(n => n.Type == "retour");
        Assert.Contains("0,600 TND", message.Contenu);
    }

    [Fact]
    public async Task Rappels_et_retards_sont_planifies_une_seule_fois_par_palier()
    {
        using var f = new Fixture();
        ActiverWhatsApp(f, "u1", "+21622123456");
        var notif = Notif(f);
        var plan = Planificateur(f, notif);
        var emprunt = (await new EmpruntService(f.Db, f.Temps, notif).EmprunterAsync("u1", f.AjouterLivre().Id)).Valeur!;

        Assert.Equal(0, await plan.PlanifierAsync(f.Temps.GetUtcNow().UtcDateTime));

        f.Temps.Advance(TimeSpan.FromDays(19));
        var maintenant = f.Temps.GetUtcNow().UtcDateTime;
        var premier = Assert.Single(await plan.CalculerAsync(maintenant));
        Assert.Equal($"rappel3:{emprunt.Id}", premier.Cle);
        Assert.Contains("dans 2 jours", premier.Message.Texte);
        Assert.Equal(1, await plan.PlanifierAsync(maintenant));
        Assert.Equal(0, await plan.PlanifierAsync(maintenant));

        f.Temps.Advance(TimeSpan.FromDays(1));
        var veille = Assert.Single(await plan.CalculerAsync(f.Temps.GetUtcNow().UtcDateTime));
        Assert.Equal($"rappel1:{emprunt.Id}", veille.Cle);
        Assert.Contains("demain", veille.Message.Texte);
        await plan.PlanifierAsync(f.Temps.GetUtcNow().UtcDateTime);

        f.Temps.Advance(TimeSpan.FromDays(1));
        var jour = Assert.Single(await plan.CalculerAsync(f.Temps.GetUtcNow().UtcDateTime));
        Assert.Equal($"echeance:{emprunt.Id}", jour.Cle);
        Assert.Contains("aujourd'hui", jour.Message.Texte);
        await plan.PlanifierAsync(f.Temps.GetUtcNow().UtcDateTime);

        f.Temps.Advance(TimeSpan.FromDays(1));
        var retard = Assert.Single(await plan.CalculerAsync(f.Temps.GetUtcNow().UtcDateTime));
        Assert.Equal($"retard:{emprunt.Id}:0", retard.Cle);
        Assert.Contains("0,200 TND", retard.Message.Texte);
        await plan.PlanifierAsync(f.Temps.GetUtcNow().UtcDateTime);

        f.Temps.Advance(TimeSpan.FromDays(7));
        var suivant = Assert.Single(await plan.CalculerAsync(f.Temps.GetUtcNow().UtcDateTime));
        Assert.Equal($"retard:{emprunt.Id}:1", suivant.Cle);
        Assert.Contains("1,600 TND", suivant.Message.Texte);
    }

    [Fact]
    public async Task Un_livre_rendu_n_est_plus_relance()
    {
        using var f = new Fixture();
        ActiverWhatsApp(f, "u1", "+21622123456");
        var notif = Notif(f);
        var service = new EmpruntService(f.Db, f.Temps, notif);
        var emprunt = (await service.EmprunterAsync("u1", f.AjouterLivre().Id)).Valeur!;
        f.Temps.Advance(TimeSpan.FromDays(25));
        await service.RetournerAsync(emprunt.Id);

        Assert.Empty(await Planificateur(f, notif).CalculerAsync(f.Temps.GetUtcNow().UtcDateTime));
    }

    [Fact]
    public async Task Le_personnel_recoit_un_point_du_jour_avec_les_retards()
    {
        using var f = new Fixture();
        var notif = Notif(f);
        await new EmpruntService(f.Db, f.Temps, notif).EmprunterAsync("u1", f.AjouterLivre().Id);
        f.Db.Roles.Add(new IdentityRole("Bibliothecaire") { Id = "r1", NormalizedName = "BIBLIOTHECAIRE" });
        f.Db.UserRoles.Add(new IdentityUserRole<string> { UserId = "u2", RoleId = "r1" });
        f.Db.SaveChanges();
        ActiverWhatsApp(f, "u2", "+21698123456");
        f.Temps.Advance(TimeSpan.FromDays(25));

        var plan = await Planificateur(f, notif).CalculerAsync(f.Temps.GetUtcNow().UtcDateTime);

        var point = Assert.Single(plan, p => p.Type == "briefing");
        Assert.StartsWith("briefing:u2:", point.Cle);
        Assert.Contains("1 emprunt(s) en retard", point.Message.Texte);
    }

    [Fact]
    public async Task Les_messages_proactifs_attendent_la_fenetre_horaire_mais_pas_les_confirmations()
    {
        using var f = new Fixture();
        f.Temps.SetUtcNow(new DateTimeOffset(2026, 11, 20, 22, 30, 0, TimeSpan.Zero));
        var notif = Notif(f);
        var distributeur = Distributeur(f, notif);
        await notif.AjouterAsync("u1", "+21622123456", "emprunt", ModelesMessages.MessageTest("A"), "t:transactionnel", proactive: false);
        await notif.AjouterAsync("u1", "+21622123456", "rappel", ModelesMessages.MessageTest("A"), "t:proactif", proactive: true);

        Assert.Equal(1, await distributeur.EnvoyerEnAttenteAsync());
        Assert.Equal(StatutNotification.Simulee, f.Db.Notifications.Single(n => n.Cle == "t:transactionnel").Statut);
        Assert.Equal(StatutNotification.Planifiee, f.Db.Notifications.Single(n => n.Cle == "t:proactif").Statut);

        f.Temps.SetUtcNow(new DateTimeOffset(2026, 11, 21, 9, 0, 0, TimeSpan.Zero));
        Assert.Equal(1, await distributeur.EnvoyerEnAttenteAsync());
        Assert.Equal(StatutNotification.Simulee, f.Db.Notifications.Single(n => n.Cle == "t:proactif").Statut);
    }

    [Fact]
    public async Task Un_envoi_en_echec_est_retente_puis_abandonne_apres_trois_essais()
    {
        using var f = new Fixture();
        var notif = Notif(f);
        var distributeur = Distributeur(f, notif, new SenderEchec());
        await notif.AjouterAsync("u1", "+21622123456", "emprunt", ModelesMessages.MessageTest("A"), "t:echec", proactive: false);

        await distributeur.EnvoyerEnAttenteAsync();
        var n = f.Db.Notifications.Single();
        Assert.Equal(StatutNotification.Planifiee, n.Statut);
        Assert.Equal(1, n.Tentatives);
        Assert.Equal("Réseau indisponible", n.Erreur);

        f.Temps.Advance(TimeSpan.FromMinutes(3));
        await distributeur.EnvoyerEnAttenteAsync();
        f.Temps.Advance(TimeSpan.FromMinutes(5));
        await distributeur.EnvoyerEnAttenteAsync();

        f.Db.ChangeTracker.Clear();
        Assert.Equal(StatutNotification.Echec, f.Db.Notifications.Single().Statut);
        Assert.Equal(3, f.Db.Notifications.Single().Tentatives);
    }

    [Fact]
    public async Task La_meme_cle_ne_cree_qu_un_message()
    {
        using var f = new Fixture();
        var notif = Notif(f);

        Assert.True(await notif.AjouterAsync("u1", "+21622123456", "test", ModelesMessages.MessageTest("A"), "cle-unique", false));
        Assert.False(await notif.AjouterAsync("u1", "+21622123456", "test", ModelesMessages.MessageTest("A"), "cle-unique", false));
        Assert.Single(f.Db.Notifications);
    }

    [Fact]
    public async Task Le_journal_masque_les_numeros()
    {
        using var f = new Fixture();
        var notif = Notif(f);
        await notif.AjouterAsync("u1", "+21622123456", "test", ModelesMessages.MessageTest("A"), "cle-1", false);

        var journal = await notif.ListerAsync(null, 10);

        Assert.DoesNotContain("22123", journal[0].Destinataire);
    }
}
