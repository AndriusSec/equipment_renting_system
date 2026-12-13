using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using PROJEKTAS.Models;

namespace PROJEKTAS.Data
{
    public class PROJEKTASContext : IdentityDbContext<User>
    {
        public PROJEKTASContext(DbContextOptions<PROJEKTASContext> options):base(options)
        {

        }
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<EquipmentCategory>().HasData(
                new EquipmentCategory { Id = 1, Name = "Gręžimo, sukimo ir matavimo įrankiai" },
                new EquipmentCategory { Id = 2, Name = "Pjovimo įrankiai" }
            );

            modelBuilder.Entity<Equipment>()
            .HasIndex(e => e.InventoryNumber).IsUnique();

            modelBuilder.Entity<Equipment>().HasData(
                new Equipment
                {
                    Id = 1,
                    Name = "Akumuliatorinis gręžtuvas",
                    InventoryNumber = "IR-001",
                    Description = "Gręžtuvas su dviem akumuliatoriais ir įkrovikliu.",
                    CategoryId = 1
                },
                new Equipment
                {
                    Id = 2,
                    Name = "Smūginis suktuvas",
                    InventoryNumber = "IR-002",
                    Description = "Akumuliatorinis suktuvas varžtams sukti.",
                    CategoryId = 1
                },
                new Equipment
                {
                    Id = 3,
                    Name = "Diskinis pjūklas",
                    InventoryNumber = "IR-003",
                    Description = "Elektrinis diskinis pjūklas medienai pjauti.",
                    CategoryId = 2
                },
                new Equipment
                {
                    Id = 4,
                    Name = "Siaurapjūklis",
                    InventoryNumber = "IR-004",
                    Description = "Elektrinis siaurapjūklis tiesiems ir lenktiems pjūviams.",
                    CategoryId = 2
                });

            modelBuilder.Entity<Equipment>()
            .HasOne<EquipmentCategory>()
            .WithMany()
            .HasForeignKey(equipment => equipment.CategoryId)
            .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<EquipmentReservation>(reservation =>
            {
                reservation.HasIndex(r => new { r.EquipmentId, r.StartsAtUtc });
                reservation.HasOne<Equipment>().WithMany()
                    .HasForeignKey(r => r.EquipmentId).OnDelete(DeleteBehavior.NoAction);
                reservation.HasOne<User>().WithMany()
                    .HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.NoAction);
                reservation.ToTable("EquipmentReservations", table =>
                    table.HasCheckConstraint("CK_EquipmentReservations_Period", "[EndsAtUtc] > [StartsAtUtc]"));
            });
        }

        public DbSet<Equipment> EquipmentItems { get; set; }

        public DbSet<RefreshToken> RefreshTokens { get; set; }

        public DbSet<EquipmentCategory> EquipmentCategories => Set<EquipmentCategory>();

        public DbSet<EquipmentReservation> EquipmentReservations => Set<EquipmentReservation>();

        public DbSet<InventoryEvent> InventoryEvents => Set<InventoryEvent>();

        public static async Task SeedRoles(IApplicationBuilder applicationBuilder)
        {
            using (var serviceScope = applicationBuilder.ApplicationServices.CreateScope())
            {
                var roleManager = serviceScope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
                if(!await roleManager.RoleExistsAsync(PROJEKTAS.ViewModels.Authentication.UserRoles.Admin))
                {
                    await roleManager.CreateAsync(new IdentityRole(PROJEKTAS.ViewModels.Authentication.UserRoles.Admin));
                }

                if (!await roleManager.RoleExistsAsync(PROJEKTAS.ViewModels.Authentication.UserRoles.User))
                {
                    await roleManager.CreateAsync(new IdentityRole(PROJEKTAS.ViewModels.Authentication.UserRoles.User));
                }

                if (!await roleManager.RoleExistsAsync(PROJEKTAS.ViewModels.Authentication.UserRoles.Manager))
                {
                    await roleManager.CreateAsync(new IdentityRole(PROJEKTAS.ViewModels.Authentication.UserRoles.Manager));
                }
            }
        }
    }
}
