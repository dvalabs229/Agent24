using Agent24.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Agent24.Data;

public class AppDbContext : IdentityDbContext<ApplicationUser>
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<Commerce> Commerces => Set<Commerce>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<Message> Messages => Set<Message>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // En premier : configure les tables Identity (AspNetUsers, AspNetRoles...).
        base.OnModelCreating(modelBuilder);

        // Un identifiant WhatsApp ne peut être enregistré qu'une fois PAR CONVERSATION (et non globalement) :
        // un message envoyé d'un commerce à un autre porte le même identifiant des deux côtés.
        // SQLite accepte plusieurs valeurs NULL dans un index unique.
        modelBuilder.Entity<Message>()
            .HasIndex(m => new { m.ConversationId, m.IdExterne })
            .IsUnique();

        // Enums stockés en texte ("Auto", "Entrant"...) plutôt qu'en nombre.
        modelBuilder.Entity<Message>()
            .Property(m => m.Sens)
            .HasConversion<string>();

        // Valeur par défaut "Texte" : les messages déjà en base restent du texte après la migration.
        modelBuilder.Entity<Message>()
            .Property(m => m.TypeContenu)
            .HasConversion<string>()
            .HasDefaultValue(TypeContenu.Texte);

        modelBuilder.Entity<Conversation>()
            .Property(c => c.Mode)
            .HasConversion<string>();

        // Un compte appartient à un commerce. Restrict : supprimer un commerce ne supprime jamais de comptes
        // en silence (la suppression est refusée tant qu'un compte y est rattaché).
        modelBuilder.Entity<ApplicationUser>()
            .HasOne(u => u.Commerce)
            .WithMany()
            .HasForeignKey(u => u.CommerceId)
            .OnDelete(DeleteBehavior.Restrict);

        // Un utilisateur wuzapi (nom et jeton) n'appartient qu'à un seul commerce.
        // SQLite accepte plusieurs valeurs NULL dans un index unique.
        modelBuilder.Entity<Commerce>()
            .HasIndex(c => c.NomSessionWuzapi)
            .IsUnique();

        modelBuilder.Entity<Commerce>()
            .HasIndex(c => c.TokenWuzapi)
            .IsUnique();

        modelBuilder.Entity<Conversation>()
            .Property(c => c.NumeroTelephone)
            .HasMaxLength(20);

        // Retrouver vite la conversation d'un client chez un commerçant.
        modelBuilder.Entity<Conversation>()
            .HasIndex(c => new { c.CommerceId, c.NumeroClient });
    }
}
