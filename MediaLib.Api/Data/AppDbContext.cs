using MediaLib.Api.Models;
using MediaLib.Api.Services;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace MediaLib.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityDbContext<Utilisateur>(options)
{
    public DbSet<Livre> Livres => Set<Livre>();
    public DbSet<Auteur> Auteurs => Set<Auteur>();
    public DbSet<Categorie> Categories => Set<Categorie>();
    public DbSet<Emprunt> Emprunts => Set<Emprunt>();
    public DbSet<Avis> Avis => Set<Avis>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<Image> Images => Set<Image>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<TraceAgent> TracesAgents => Set<TraceAgent>();
    public DbSet<ActionAgent> ActionsAgents => Set<ActionAgent>();
    public DbSet<MessageAgent> MessagesAgents => Set<MessageAgent>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        Normaliser();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        Normaliser();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    void Normaliser()
    {
        foreach (var e in ChangeTracker.Entries().Where(x => x.State is EntityState.Added or EntityState.Modified))
        {
            switch (e.Entity)
            {
                case Livre l: l.TitreNorm = Texte.Normaliser(l.Titre); break;
                case Auteur a: a.NomNorm = Texte.Normaliser(a.Prenom + " " + a.Nom); break;
                case Categorie c: c.LibelleNorm = Texte.Normaliser(c.Libelle); break;
            }
        }
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.Entity<Utilisateur>(e =>
        {
            e.Property(u => u.Nom).HasMaxLength(60);
            e.Property(u => u.Prenom).HasMaxLength(60);
            e.Property(u => u.AvatarRef).HasMaxLength(40);
            e.Property(u => u.Telephone).HasMaxLength(20);
        });

        b.Entity<Livre>(e =>
        {
            e.Property(l => l.Titre).HasMaxLength(200).IsRequired();
            e.Property(l => l.Isbn).HasMaxLength(13).IsRequired();
            e.HasIndex(l => l.Isbn).IsUnique();
            e.Property(l => l.NombreDisponibles).IsConcurrencyToken();
            e.HasOne(l => l.Auteur).WithMany(a => a.Livres).HasForeignKey(l => l.AuteurId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(l => l.Categorie).WithMany(c => c.Livres).HasForeignKey(l => l.CategorieId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Auteur>(e =>
        {
            e.Property(a => a.Nom).HasMaxLength(80).IsRequired();
            e.Property(a => a.Prenom).HasMaxLength(80).IsRequired();
        });

        b.Entity<Categorie>(e =>
        {
            e.Property(c => c.Libelle).HasMaxLength(80).IsRequired();
            e.HasIndex(c => c.Libelle).IsUnique();
        });

        b.Entity<Emprunt>(e =>
        {
            e.HasOne(x => x.Livre).WithMany(l => l.Emprunts).HasForeignKey(x => x.LivreId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Utilisateur).WithMany(u => u.Emprunts).HasForeignKey(x => x.UtilisateurId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.UtilisateurId, x.DateRetourEffective });
        });

        b.Entity<Avis>(e =>
        {
            e.HasOne(x => x.Livre).WithMany(l => l.Avis).HasForeignKey(x => x.LivreId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Utilisateur).WithMany().HasForeignKey(x => x.UtilisateurId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.LivreId, x.UtilisateurId }).IsUnique();
            e.Property(x => x.Commentaire).HasMaxLength(1000);
        });

        b.Entity<Image>(e => e.Property(i => i.TypeMime).HasMaxLength(40));

        b.Entity<Notification>(e =>
        {
            e.HasIndex(n => n.Cle).IsUnique();
            e.HasIndex(n => new { n.Statut, n.PlanifieeLe });
            e.Property(n => n.Cle).HasMaxLength(120);
            e.Property(n => n.Destinataire).HasMaxLength(20);
            e.Property(n => n.Type).HasMaxLength(40);
            e.Property(n => n.Modele).HasMaxLength(60);
        });

        b.Entity<TraceAgent>(e =>
        {
            e.HasIndex(t => t.Date);
            e.Property(t => t.Entree).HasMaxLength(600);
            e.Property(t => t.Sortie).HasMaxLength(600);
        });

        b.Entity<ActionAgent>(e =>
        {
            e.HasKey(a => a.Id);
            e.Property(a => a.Id).HasMaxLength(40);
            e.HasIndex(a => new { a.UtilisateurId, a.Statut });
        });
        b.Entity<MessageAgent>(e => e.HasIndex(m => new { m.UtilisateurId, m.Date }));

        b.Entity<RefreshToken>(e => e.HasIndex(x => x.TokenHash).IsUnique());
    }
}
