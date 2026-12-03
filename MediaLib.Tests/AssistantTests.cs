using MediaLib.Api.Agents;
using MediaLib.Api.Services;

namespace MediaLib.Tests;

public class AssistantTests
{
    static AssistantLocal Local(Fixture f) =>
        new(new LivreService(f.Db), new EmpruntService(f.Db, f.Temps), new CategorieService(f.Db), new AuteurService(f.Db));

    static AgentContexte Visiteur() => new(null, "Visiteur", []);

    [Fact]
    public async Task Resume_d_un_livre_malgre_les_mots_parasites_et_la_casse()
    {
        using var f = new Fixture();
        RechercheTests.Ajouter(f, "Le Meurtre de Roger Ackroyd", "Poirot enquête à King's Abbot.");
        var ctx = Visiteur();

        var r = await Local(f).RepondreAsync("faire un resume sur le meurtre de roger ackroyd", ctx);

        Assert.Contains("Poirot enquête", r);
        Assert.Single(ctx.Livres);
    }

    [Fact]
    public async Task Pronom_designe_le_dernier_livre_de_la_conversation()
    {
        using var f = new Fixture();
        var livre = RechercheTests.Ajouter(f, "Le Petit Prince", "Un aviateur rencontre un petit prince.");
        var ctx = Visiteur();
        ctx.LivreContexteId = livre.Id;

        var r = await Local(f).RepondreAsync("est-il disponible ?", ctx);

        Assert.Contains("exemplaire", r);
    }

    [Fact]
    public async Task Faute_de_frappe_dans_le_titre_est_toleree()
    {
        using var f = new Fixture();
        RechercheTests.Ajouter(f, "Le Meurtre de Roger Ackroyd", "Résumé.");
        var ctx = Visiteur();

        await Local(f).RepondreAsync("livre roger ackroid", ctx);

        Assert.Single(ctx.Livres);
    }

    [Fact]
    public async Task Recherche_guidee_demande_de_se_connecter_pour_les_emprunts()
    {
        using var f = new Fixture();

        var r = await Local(f).RepondreAsync("mes emprunts", Visiteur());

        Assert.Contains("Connectez-vous", r);
    }
}
