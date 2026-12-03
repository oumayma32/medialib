using MediaLib.Api.Models;
using MediaLib.Shared;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MediaLib.Api.Data;

public static class DbSeeder
{
    public const string MotDePasseMembre = "Membre123!";
    public const string MotDePasseBiblio = "Biblio123!";
    public const string MotDePasseAdmin = "Admin123!";

    public static async Task InitialiserAsync(IServiceProvider sp, bool donneesDeDemo)
    {
        var db = sp.GetRequiredService<AppDbContext>();
        if (db.Database.GetMigrations().Any()) await db.Database.MigrateAsync();
        else
        {
            await db.Database.EnsureCreatedAsync();
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE IF NOT EXISTS "MessagesAgents" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_MessagesAgents" PRIMARY KEY AUTOINCREMENT,
                    "UtilisateurId" TEXT NOT NULL,
                    "Date" TEXT NOT NULL,
                    "Role" TEXT NOT NULL,
                    "Contenu" TEXT NOT NULL,
                    "DonneesJson" TEXT NULL
                );
                CREATE INDEX IF NOT EXISTS "IX_MessagesAgents_UtilisateurId_Date" ON "MessagesAgents" ("UtilisateurId", "Date");
                """);
        }

        var rm = sp.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var r in Roles.Tous)
            if (!await rm.RoleExistsAsync(r)) await rm.CreateAsync(new IdentityRole(r));

        if (!donneesDeDemo || await db.Livres.AnyAsync()) return;
        var um = sp.GetRequiredService<UserManager<Utilisateur>>();
        var now = DateTime.UtcNow;

        async Task<Utilisateur> Compte(string email, string mdp, string nom, string prenom, string role, string avatar, string telephone)
        {
            var u = new Utilisateur { UserName = email, Email = email, EmailConfirmed = true, Nom = nom, Prenom = prenom, AvatarRef = avatar, Telephone = telephone, WhatsAppActif = true, DateInscription = now.AddMonths(-6) };
            var res = await um.CreateAsync(u, mdp);
            if (!res.Succeeded) throw new InvalidOperationException(string.Join("; ", res.Errors.Select(e => e.Description)));
            await um.AddToRoleAsync(u, role);
            return u;
        }
        var membre = await Compte("membre@medialib.tn", MotDePasseMembre, "Ben Salah", "Amira", Roles.Membre, "avatar:3", "+21622123456");
        var biblio = await Compte("biblio@medialib.tn", MotDePasseBiblio, "Trabelsi", "Karim", Roles.Bibliothecaire, "avatar:6", "+21698123456");
        await Compte("admin@medialib.tn", MotDePasseAdmin, "Zribi", "Sonia", Roles.Admin, "avatar:9", "+21655123456");

        var auteurs = new[]
        {
            ("Victor", "Hugo", "Écrivain français du XIXe siècle, figure majeure du romantisme."),
            ("Albert", "Camus", "Écrivain et philosophe français, prix Nobel de littérature 1957."),
            ("Jules", "Verne", "Pionnier du roman d'aventures et d'anticipation scientifique."),
            ("Agatha", "Christie", "Reine du roman policier à énigme."),
            ("Isaac", "Asimov", "Auteur américain de science-fiction et vulgarisateur scientifique."),
            ("George", "Orwell", "Romancier et essayiste britannique, observateur critique du totalitarisme."),
            ("Naguib", "Mahfouz", "Romancier égyptien, prix Nobel de littérature 1988."),
            ("Antoine", "de Saint-Exupéry", "Écrivain et aviateur français."),
            ("Mahmoud", "Messadi", "Écrivain et homme politique tunisien."),
            ("Albert", "Memmi", "Écrivain et essayiste tunisien d'expression française."),
        }.Select(a => new Auteur { Prenom = a.Item1, Nom = a.Item2, Biographie = a.Item3 }).ToList();
        var categories = new[] { "Roman", "Science-fiction", "Policier", "Essai", "Jeunesse" }
            .Select(l => new Categorie { Libelle = l }).ToList();
        db.Auteurs.AddRange(auteurs);
        db.Categories.AddRange(categories);
        await db.SaveChangesAsync();

        (string, int, int, int)[] data =
        [
            ("Les Misérables", 0, 0, 1862), ("Notre-Dame de Paris", 0, 0, 1831), ("Le Dernier Jour d'un condamné", 0, 3, 1829),
            ("L'Étranger", 1, 0, 1942), ("La Peste", 1, 0, 1947), ("Le Mythe de Sisyphe", 1, 3, 1942),
            ("Vingt mille lieues sous les mers", 2, 1, 1870), ("Voyage au centre de la Terre", 2, 1, 1864), ("Le Tour du monde en quatre-vingts jours", 2, 4, 1872),
            ("Le Crime de l'Orient-Express", 3, 2, 1934), ("Mort sur le Nil", 3, 2, 1937), ("Le Meurtre de Roger Ackroyd", 3, 2, 1926),
            ("Fondation", 4, 1, 1951), ("Les Robots", 4, 1, 1950), ("La Fin de l'éternité", 4, 1, 1955),
            ("1984", 5, 1, 1949), ("La Ferme des animaux", 5, 0, 1945), ("Hommage à la Catalogne", 5, 3, 1938),
            ("Impasse des deux palais", 6, 0, 1956), ("Les Fils de la médina", 6, 0, 1959), ("Le Voleur et les Chiens", 6, 0, 1961),
            ("Le Petit Prince", 7, 4, 1943), ("Vol de nuit", 7, 0, 1931), ("Terre des hommes", 7, 3, 1939),
            ("Le Barrage", 8, 0, 1955), ("Naissance de l'oubli", 8, 0, 1945), ("Ainsi parlait Abou Hurayra", 8, 0, 1973),
            ("La Statue de sel", 9, 0, 1953), ("Portrait du colonisé", 9, 3, 1957), ("Agar", 9, 0, 1955),
        ];
        string[] resumes =
        [
            "Dans la France du XIXe siècle, Jean Valjean, ancien forçat, tente de se racheter tout en étant poursuivi par l'inspecteur Javert. Une fresque sur la misère, la justice et la rédemption.",
            "Dans le Paris médiéval de 1482, le sonneur bossu Quasimodo, l'archidiacre Frollo et le poète Gringoire gravitent autour de la belle bohémienne Esmeralda.",
            "Un homme condamné à mort raconte ses dernières semaines. Victor Hugo y livre un plaidoyer contre la peine capitale.",
            "Meursault, employé à Alger, enterre sa mère sans larmes puis commet un meurtre sur une plage. Son procès interroge l'absurde et l'indifférence.",
            "À Oran, une épidémie de peste enferme la ville. Le docteur Rieux et ses compagnons luttent ensemble contre le fléau.",
            "Essai philosophique sur l'absurde : faut-il se révolter ou renoncer face à un monde sans sens ? Camus imagine un Sisyphe heureux.",
            "Le professeur Aronnax embarque à bord du Nautilus, sous-marin du mystérieux capitaine Nemo, pour un voyage au fond des océans.",
            "Le professeur Lidenbrock, son neveu Axel et le guide Hans descendent par un volcan islandais vers les entrailles du globe.",
            "Phileas Fogg parie qu'il peut faire le tour du monde en 80 jours. Avec son valet Passepartout, il affronte obstacles et poursuites.",
            "Bloqué par la neige, l'Orient-Express est le théâtre d'un meurtre. Hercule Poirot doit démêler les mensonges des passagers.",
            "Lors d'une croisière sur le Nil, une riche héritière est assassinée. Hercule Poirot enquête parmi les passagers.",
            "Dans le village de King's Abbot, Roger Ackroyd est retrouvé mort. Hercule Poirot reprend du service pour une conclusion restée célèbre.",
            "Pour abréger la chute de l'Empire galactique, le mathématicien Hari Seldon fonde une Fondation chargée de préserver le savoir.",
            "Recueil de nouvelles autour des trois lois de la robotique et des dilemmes que posent les machines pensantes.",
            "Des Techniciens de l'Éternité modifient le cours du temps. L'un d'eux, Andrew Harlan, remet en cause sa mission par amour.",
            "Dans un régime totalitaire dirigé par Big Brother, Winston Smith tente de penser librement et de vivre un amour interdit.",
            "Des animaux chassent le fermier et fondent une république égalitaire, que les cochons transforment peu à peu en dictature.",
            "Témoignage d'Orwell, volontaire pendant la guerre d'Espagne, sur la vie au front et les divisions du camp républicain.",
            "Premier volume de la Trilogie du Caire : une famille dominée par un père autoritaire, entre tradition et désir de liberté, dans l'Égypte des années 1910.",
            "Dans une ruelle du Caire, une saga allégorique sur le pouvoir, la propriété et la quête de justice d'une famille.",
            "Said Mahran sort de prison, déterminé à se venger de ceux qui l'ont trahi. Sa traque tourne à la spirale tragique.",
            "Un aviateur échoué dans le désert rencontre un petit prince venu d'une autre planète, qui lui raconte ses voyages et son amitié avec une rose et un renard.",
            "Rivière, directeur d'une ligne aéropostale, impose les vols de nuit au prix de lourds sacrifices humains.",
            "Souvenirs d'aviateur : l'amitié, le courage et la solidarité entre les hommes face aux éléments.",
            "Roman de l'écrivain tunisien Mahmoud Messadi, drame philosophique sur la liberté de l'homme face à la fatalité.",
            "Œuvre de Mahmoud Messadi, réflexion littéraire sur le temps, la mémoire et l'oubli.",
            "Œuvre de Mahmoud Messadi : un récit à la recherche du sens et de la vérité, porté par le narrateur Abou Hurayra.",
            "Mordekhaï Alexandre Benillouche, jeune Juif tunisien pauvre, raconte son enfance, ses études et sa quête d'identité entre trois cultures.",
            "Essai qui analyse la situation du colonisé et du colonisateur et les mécanismes de la domination coloniale.",
            "Un jeune Tunisien épouse une Française : leur couple se heurte aux différences de culture et de religion.",
        ];
        var livres = new List<Livre>();
        for (var i = 0; i < data.Length; i++)
        {
            var (titre, a, c, annee) = data[i];
            var exemplaires = 2 + i % 4;
            livres.Add(new Livre
            {
                Titre = titre, AnneePublication = annee, NombreExemplaires = exemplaires, NombreDisponibles = exemplaires,
                Isbn = IsbnHelper.CompleterIsbn13($"978{200_000_000 + i * 7919:D9}"),
                Resume = resumes[i], PrixMillimes = 500 + i % 4 * 500,
                AuteurId = auteurs[a].Id, CategorieId = categories[c].Id, DateAjout = now.AddDays(-(data.Length - i)),
            });
        }
        db.Livres.AddRange(livres);
        await db.SaveChangesAsync();

        var avisDeja = new HashSet<(int, string)>();
        for (var k = 0; k < 14; k++)
        {
            var u = k % 2 == 0 ? membre : biblio;
            var l = livres[(k * 5 + 1) % livres.Count];
            var debut = now.AddDays(-(k * 11 + 3));
            db.Emprunts.Add(new Emprunt
            {
                LivreId = l.Id, UtilisateurId = u.Id, DateEmprunt = debut, PrixMillimes = l.PrixMillimes,
                DateRetourPrevue = debut.AddDays(Regles.DureeEmpruntJours), DateRetourEffective = debut.AddDays(14 + k % 5),
            });
            if (avisDeja.Add((l.Id, u.Id)))
                db.Avis.Add(new Avis { LivreId = l.Id, UtilisateurId = u.Id, Note = 3 + k % 3, Date = debut.AddDays(15), Commentaire = k % 3 == 0 ? "Une très belle lecture." : null });
        }
        foreach (var (idx, jours) in new[] { (10, 5), (12, 30) })
        {
            var l = livres[idx];
            l.NombreDisponibles--;
            db.Emprunts.Add(new Emprunt
            {
                LivreId = l.Id, UtilisateurId = membre.Id, DateEmprunt = now.AddDays(-jours), PrixMillimes = l.PrixMillimes,
                DateRetourPrevue = now.AddDays(-jours + Regles.DureeEmpruntJours),
            });
        }
        await db.SaveChangesAsync();
    }
}
