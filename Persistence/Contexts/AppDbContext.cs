using Microsoft.EntityFrameworkCore;
using Domain.Entities;
using Domain.Enums;
using Persistence.Configurations; // <-- eklendi

namespace Persistence.Contexts
{
    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> opts)
            : base(opts) { }

        public DbSet<Expense> Expenses { get; set; }
        public DbSet<House> Houses { get; set; }
        public DbSet<HouseMember> HouseMembers { get; set; }
        public DbSet<HouseNoteSection> HouseNoteSections { get; set; }
        public DbSet<HouseNoteItem> HouseNoteItems { get; set; }
        public DbSet<Invitation> Invitations { get; set; }
        public DbSet<Payment> Payments { get; set; } = null!;
        public DbSet<PersonalExpense> PersonalExpenses { get; set; }
        public DbSet<Share> Shares { get; set; }
        public DbSet<User> Users { get; set; }
        public DbSet<VerificationCode> VerificationCodes { get; set; }
        public DbSet<Bill> Bills { get; set; }
        public DbSet<BillShare> BillShares { get; set; }
        public DbSet<BillDocument> BillDocuments { get; set; }

        // ✔ LedgerLine kullanıyoruz (LedgerEntry yerine)
        public DbSet<LedgerLine> LedgerLines { get; set; }
        public DbSet<PaymentAllocation> PaymentAllocations { get; set; }

        public DbSet<RecurringCharge> RecurringCharges { get; set; } = null!;
        public DbSet<ChargeCycle> ChargeCycles { get; set; } = null!;
        public DbSet<ChargeCycleShare> ChargeCycleShares { get; set; } = null!;
        public DbSet<Receipt> Receipts { get; set; } = null!;
        public DbSet<ReceiptItem> ReceiptItems { get; set; } = null!;
        public DbSet<RefreshToken> RefreshTokens { get; set; } = null!;
        public DbSet<QuickExpenseTemplate> QuickExpenseTemplates { get; set; } = null!;
        public DbSet<PushDevice> PushDevices { get; set; } = null!;
        public DbSet<UserNotification> UserNotifications { get; set; } = null!;
        public DbSet<MealPlan> MealPlans { get; set; } = null!;
        public DbSet<UserFoodPreference> UserFoodPreferences { get; set; } = null!;
        public DbSet<MealIngredientRow> MealIngredients { get; set; } = null!;
        public DbSet<MealRecipeRow> MealRecipes { get; set; } = null!;
        public DbSet<MealRecipeItemRow> MealRecipeItems { get; set; } = null!;
        public DbSet<MealRecipeStepRow> MealRecipeSteps { get; set; } = null!;
        public DbSet<MealRecipeMethodRow> MealRecipeMethods { get; set; } = null!;
        public DbSet<AppAdmin> AppAdmins { get; set; } = null!;

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // Expense: precision and restrict cascade for two user FKs
            modelBuilder.Entity<Expense>(eb =>
            {
                eb.Property(e => e.Tutar).HasPrecision(18, 2);
                eb.Property(e => e.OrtakHarcamaTutari).HasPrecision(18, 2);

                eb.HasOne(e => e.OdeyenUser)
                  .WithMany()
                  .HasForeignKey(e => e.OdeyenUserId)
                  .OnDelete(DeleteBehavior.Restrict);

                eb.HasOne(e => e.KaydedenUser)
                  .WithMany()
                  .HasForeignKey(e => e.KaydedenUserId)
                  .OnDelete(DeleteBehavior.Restrict);
            });

            // Payment: precision and restrict cascade
            modelBuilder.Entity<Payment>(pb =>
            {
                pb.Property(p => p.Tutar).HasPrecision(18, 2);
                pb.Property(p => p.RowVersion).IsRowVersion();

                // Enum int olarak saklanır, default BankTransfer
                pb.Property(p => p.PaymentMethod)
                  .HasConversion<int>()
                  .HasDefaultValue(PaymentMethod.BankTransfer)
                  .HasSentinel((PaymentMethod)0);

                // PaymentStatus enum mapping
                pb.Property(p => p.Status)
                  .HasConversion<int>()
                  .HasDefaultValue(PaymentStatus.Pending)
                  .HasSentinel((PaymentStatus)0);

                pb.Property(p => p.DekontUrl).HasMaxLength(400);
            });

            // PersonalExpense: precision
            modelBuilder.Entity<PersonalExpense>(peb =>
            {
                peb.Property(pe => pe.Tutar).HasPrecision(18, 2);
            });

            // Share: precision
            modelBuilder.Entity<Share>(sb =>
            {
                sb.Property(s => s.PaylasimTutar).HasPrecision(18, 2);
                sb.Property(s => s.Date).HasColumnName("Date");
                sb.HasOne(s => s.Expense)
                  .WithMany(e => e.Shares)
                  .HasForeignKey(s => s.ExpenseId)
                  .OnDelete(DeleteBehavior.Cascade);
                sb.HasOne(s => s.User)
                  .WithMany()
                  .HasForeignKey(s => s.UserId)
                  .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<HouseMember>()
                .HasKey(hm => new { hm.HouseId, hm.UserId });

            modelBuilder.Entity<RefreshToken>(token =>
            {
                token.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
                token.Property(x => x.ReplacedByTokenHash).HasMaxLength(64);
                token.HasIndex(x => x.TokenHash).IsUnique();
                token.HasIndex(x => new { x.UserId, x.ExpiresAt });
                token.HasOne(x => x.User)
                    .WithMany()
                    .HasForeignKey(x => x.UserId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<HouseNoteSection>(section =>
            {
                section.Property(x => x.Title).HasMaxLength(80).IsRequired();
                section.HasOne(x => x.House)
                    .WithMany()
                    .HasForeignKey(x => x.HouseId)
                    .OnDelete(DeleteBehavior.Cascade);
                section.HasOne(x => x.CreatedByUser)
                    .WithMany()
                    .HasForeignKey(x => x.CreatedByUserId)
                    .OnDelete(DeleteBehavior.Restrict);
                section.HasMany(x => x.Items)
                    .WithOne(x => x.Section)
                    .HasForeignKey(x => x.SectionId)
                    .OnDelete(DeleteBehavior.Cascade);
                section.HasIndex(x => new { x.HouseId, x.DeletedAt, x.Title });
            });

            modelBuilder.Entity<HouseNoteItem>(item =>
            {
                item.Property(x => x.Content).HasMaxLength(280).IsRequired();
                item.HasOne(x => x.CreatedByUser)
                    .WithMany()
                    .HasForeignKey(x => x.CreatedByUserId)
                    .OnDelete(DeleteBehavior.Restrict);
                item.HasOne(x => x.CompletedByUser)
                    .WithMany()
                    .HasForeignKey(x => x.CompletedByUserId)
                    .OnDelete(DeleteBehavior.Restrict);
                item.HasIndex(x => new { x.SectionId, x.IsCompleted, x.DeletedAt });
            });

            modelBuilder.Entity<House>(house =>
            {
                house.Property(x => x.GroupType).HasConversion<int>().HasDefaultValue(GroupType.Home);
                house.Property(x => x.CurrencyCode).HasMaxLength(3).HasDefaultValue("TRY");
                house.HasOne(h => h.CreatorUser)
                    .WithMany()
                    .HasForeignKey(h => h.CreatorUserId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<QuickExpenseTemplate>(template =>
            {
                template.Property(x => x.Name).HasMaxLength(80).IsRequired();
                template.Property(x => x.Description).HasMaxLength(240);
                template.Property(x => x.Amount).HasPrecision(18, 2);
                template.Property(x => x.ParticipantUserIdsJson).HasMaxLength(2000);
                template.Property(x => x.PersonalAmountsJson).HasMaxLength(4000);
                template.Property(x => x.ShareUnitsJson).HasMaxLength(4000);
                template.HasIndex(x => new { x.OwnerUserId, x.HouseId, x.IsArchived });
                template.HasOne<User>().WithMany().HasForeignKey(x => x.OwnerUserId).OnDelete(DeleteBehavior.Restrict);
                template.HasOne<House>().WithMany().HasForeignKey(x => x.HouseId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<PushDevice>(device =>
            {
                device.Property(x => x.ExpoPushToken).HasMaxLength(256).IsRequired();
                device.Property(x => x.Platform).HasMaxLength(16).IsRequired();
                device.Property(x => x.LanguageCode).HasMaxLength(5).HasDefaultValue("tr").IsRequired();
                device.Property(x => x.DeviceName).HasMaxLength(120);
                device.HasIndex(x => x.ExpoPushToken).IsUnique();
                device.HasIndex(x => new { x.UserId, x.IsActive });
                device.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<UserNotification>(notification =>
            {
                notification.Property(x => x.Category).HasMaxLength(16).IsRequired();
                notification.Property(x => x.Title).HasMaxLength(200).IsRequired();
                notification.Property(x => x.Body).HasMaxLength(500).IsRequired();
                notification.Property(x => x.TitleEn).HasMaxLength(200).IsRequired();
                notification.Property(x => x.BodyEn).HasMaxLength(500).IsRequired();
                notification.Property(x => x.DataJson).HasMaxLength(1000);
                notification.Property(x => x.CreatedAt).HasDefaultValueSql("sysutcdatetime()");
                notification.HasIndex(x => new { x.UserId, x.CreatedAt });
                notification.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<MealPlan>(plan =>
            {
                plan.Property(x => x.Scope).HasMaxLength(16).IsRequired();
                plan.Property(x => x.WeekStart).HasColumnType("date");
                plan.Property(x => x.ParticipantUserIdsJson).HasMaxLength(1000).IsRequired();
                plan.Property(x => x.InputJson).IsRequired();
                plan.Property(x => x.ResultJson).IsRequired();
                plan.Property(x => x.CreatedAt).HasDefaultValueSql("sysutcdatetime()");
                plan.HasIndex(x => new { x.HouseId, x.WeekStart });
                plan.HasIndex(x => new { x.OwnerUserId, x.WeekStart });
                plan.HasOne<User>().WithMany().HasForeignKey(x => x.OwnerUserId).OnDelete(DeleteBehavior.Cascade);
                plan.HasOne<House>().WithMany().HasForeignKey(x => x.HouseId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<UserFoodPreference>(preference =>
            {
                preference.HasKey(x => x.UserId);
                preference.Property(x => x.UserId).ValueGeneratedNever();
                preference.Property(x => x.DataJson).IsRequired();
                preference.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<MealIngredientRow>(ingredient =>
            {
                ingredient.ToTable("MealIngredients");
                ingredient.HasKey(x => x.Id);
                ingredient.Property(x => x.Id).HasMaxLength(60);
                ingredient.Property(x => x.Name).HasMaxLength(120).IsRequired();
                ingredient.Property(x => x.Kind).HasMaxLength(20);
                ingredient.Property(x => x.Aisle).HasMaxLength(40);
                ingredient.Property(x => x.Unit).HasMaxLength(10);
                ingredient.Property(x => x.Packs).HasMaxLength(100);
                ingredient.Property(x => x.Allergens).HasMaxLength(100);
                ingredient.Property(x => x.Season).HasMaxLength(40);
                ingredient.Property(x => x.MeasureStyle).HasMaxLength(10);
                ingredient.Property(x => x.MeasureLabel).HasMaxLength(30);
                ingredient.Property(x => x.MeasureNote).HasMaxLength(40);
                ingredient.Property(x => x.SearchQuery).HasMaxLength(100);
                ingredient.Property(x => x.SearchCategories).HasMaxLength(300);
                ingredient.Property(x => x.SearchMust).HasMaxLength(300);
                ingredient.Property(x => x.SearchNot).HasMaxLength(1000);
                foreach (var name in new[] { nameof(MealIngredientRow.GramsPerUnit), nameof(MealIngredientRow.Price), nameof(MealIngredientRow.Protein), nameof(MealIngredientRow.Kcal),
                    nameof(MealIngredientRow.MeasureCup), nameof(MealIngredientRow.MeasureTbsp), nameof(MealIngredientRow.MeasureTsp), nameof(MealIngredientRow.MeasurePiece) })
                    ingredient.Property(name).HasPrecision(10, 2);
            });

            modelBuilder.Entity<MealRecipeRow>(recipe =>
            {
                recipe.ToTable("MealRecipes");
                recipe.HasKey(x => x.Id);
                recipe.Property(x => x.Id).HasMaxLength(80);
                recipe.Property(x => x.Name).HasMaxLength(150).IsRequired();
                recipe.Property(x => x.Type).HasMaxLength(20);
                recipe.Property(x => x.Cuisine).HasMaxLength(20);
                recipe.Property(x => x.Difficulty).HasMaxLength(10);
                recipe.Property(x => x.WaitHours).HasPrecision(5, 1);
                recipe.Property(x => x.Meals).HasMaxLength(60);
                recipe.Property(x => x.Styles).HasMaxLength(100);
                recipe.Property(x => x.Equip).HasMaxLength(100);
                recipe.Property(x => x.Sides).HasMaxLength(300);
                recipe.Property(x => x.Source).HasMaxLength(10);
                recipe.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.RecipeId).OnDelete(DeleteBehavior.Cascade);
                recipe.HasMany(x => x.Steps).WithOne().HasForeignKey(x => x.RecipeId).OnDelete(DeleteBehavior.Cascade);
                recipe.HasMany(x => x.Methods).WithOne().HasForeignKey(x => x.RecipeId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<MealRecipeItemRow>(item =>
            {
                item.ToTable("MealRecipeItems");
                item.Property(x => x.RecipeId).HasMaxLength(80);
                item.Property(x => x.IngredientId).HasMaxLength(60);
                item.Property(x => x.Grams).HasPrecision(8, 2);
                item.HasIndex(x => new { x.RecipeId, x.SortOrder });
                item.HasOne<MealIngredientRow>().WithMany().HasForeignKey(x => x.IngredientId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<MealRecipeStepRow>(step =>
            {
                step.ToTable("MealRecipeSteps");
                step.Property(x => x.RecipeId).HasMaxLength(80);
                step.Property(x => x.Method).HasMaxLength(20);
                step.Property(x => x.Text).HasMaxLength(1000).IsRequired();
                step.HasIndex(x => new { x.RecipeId, x.Method, x.SortOrder });
            });

            modelBuilder.Entity<MealRecipeMethodRow>(method =>
            {
                method.ToTable("MealRecipeMethods");
                method.HasKey(x => new { x.RecipeId, x.Method });
                method.Property(x => x.RecipeId).HasMaxLength(80);
                method.Property(x => x.Method).HasMaxLength(20);
            });

            modelBuilder.Entity<AppAdmin>(admin =>
            {
                admin.HasKey(x => x.UserId);
                admin.Property(x => x.UserId).ValueGeneratedNever();
                admin.Property(x => x.CreatedAt).HasDefaultValueSql("sysutcdatetime()");
                admin.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<Expense>()
                .HasOne(e => e.OdeyenUser)
                .WithMany()
                .HasForeignKey(e => e.OdeyenUserId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Payment>()
                .HasOne(p => p.BorcluUser)
                .WithMany()
                .HasForeignKey(p => p.BorcluUserId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Payment>()
                .HasOne(p => p.AlacakliUser)
                .WithMany()
                .HasForeignKey(p => p.AlacakliUserId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Payment>(eb =>
            {
                eb.Property(p => p.AlacakliOnayi)
                  .HasColumnType("bit")
                  .IsRequired();
            });

            modelBuilder.Entity<Bill>(eb =>
            {
                eb.Property(x => x.Amount).HasColumnType("decimal(18,2)");
                eb.Property(x => x.Month).HasMaxLength(7).IsRequired(); // "YYYY-MM"
                eb.HasIndex(x => new { x.HouseId, x.UtilityType, x.Month }).IsUnique();

                eb.HasMany(x => x.Shares)
                  .WithOne(s => s.Bill)
                  .HasForeignKey(s => s.BillId)
                  .OnDelete(DeleteBehavior.Cascade);

                eb.HasMany(x => x.Documents)
                  .WithOne(d => d.Bill)
                  .HasForeignKey(d => d.BillId)
                  .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<BillShare>(eb =>
            {
                eb.Property(x => x.ShareAmount).HasColumnType("decimal(18,2)");
            });

            modelBuilder.Entity<BillDocument>(eb =>
            {
                eb.Property(x => x.FileName).HasMaxLength(260);
                eb.Property(x => x.FilePathOrUrl).HasMaxLength(1024);
            });

            // ✔ LedgerLine (Amount/PaidAmount precision + index)
            modelBuilder.Entity<LedgerLine>(le =>
            {
                le.Property(x => x.Amount).HasColumnType("decimal(18,2)");
                le.Property(x => x.PaidAmount).HasColumnType("decimal(18,2)");
                le.Property(x => x.RowVersion).IsRowVersion();
                le.HasIndex(x => new { x.HouseId, x.FromUserId, x.ToUserId, x.CreatedAt });
            });

            modelBuilder.Entity<PaymentAllocation>(pa =>
            {
                pa.Property(x => x.Amount).HasColumnType("decimal(18,2)");
                pa.HasIndex(x => x.PaymentId);
                // ⬇️ default değer (DB tarafı)
                pa.Property(x => x.CreatedAt)
                  .HasDefaultValueSql("GETUTCDATE()");
            });

            // Recurring / ChargeCycle
            modelBuilder.Entity<RecurringCharge>(b =>
            {
                b.HasKey(x => x.Id);
                b.Property(x => x.Type).HasConversion<int>();
                b.Property(x => x.AmountMode).HasConversion<int>();
                b.Property(x => x.SplitPolicy).HasConversion<int>();
                b.Property(x => x.AccountingMode).HasConversion<int>();
                b.Property(x => x.Title).HasMaxLength(120);
                b.Property(x => x.Note).HasMaxLength(500);
                b.Property(x => x.ParticipantsJson).HasMaxLength(2000);
                b.Property(x => x.FixedAmount).HasPrecision(18, 2);
            });

            modelBuilder.Entity<ChargeCycle>(b =>
            {
                b.HasKey(x => x.Id);
                b.Property(x => x.Status).HasConversion<int>();
                b.HasIndex(x => new { x.ContractId, x.Period }).IsUnique();
                b.Property(x => x.TotalAmount).HasPrecision(18, 2);
                b.Property(x => x.FundedAmount).HasPrecision(18, 2);
            });

            modelBuilder.Entity<ChargeCycleShare>(b =>
            {
                b.HasKey(x => x.Id);
                b.Property(x => x.Status).HasConversion<int>();
                b.Property(x => x.Amount).HasPrecision(18, 2);
                b.HasIndex(x => new { x.ChargeCycleId, x.UserId }).IsUnique();
                b.HasOne(x => x.ChargeCycle)
                    .WithMany(x => x.Shares)
                    .HasForeignKey(x => x.ChargeCycleId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<Payment>(b =>
            {
                b.HasOne(p => p.Charge)
                 .WithMany()
                 .HasForeignKey(p => p.ChargeId)
                 .OnDelete(DeleteBehavior.Restrict);
            });

            // Apply external configurations (Expense/LedgerLine)
            modelBuilder.ApplyConfiguration(new ExpenseConfiguration());
            modelBuilder.ApplyConfiguration(new LedgerLineConfiguration());

            // PaymentAllocation ↔ LedgerLine (FK: LedgerLineId - long)
            modelBuilder.Entity<PaymentAllocation>(b =>
            {
                b.HasKey(x => x.Id);

                b.HasOne(x => x.Payment)
                 .WithMany()
                 .HasForeignKey(x => x.PaymentId)
                 .OnDelete(DeleteBehavior.Cascade);

                b.HasOne(x => x.LedgerLine)
                 .WithMany()
                 .HasForeignKey(x => x.LedgerLineId)
                 .OnDelete(DeleteBehavior.Cascade);
            });
            modelBuilder.Entity<PaymentAllocation>(pa =>
            {
                pa.Property(x => x.CreatedAt).HasDefaultValueSql("GETUTCDATE()");
            });

            modelBuilder.Entity<Receipt>(rb =>
            {
                rb.HasQueryFilter(x => x.DeletedAt == null);
                rb.Property(x => x.ImageUrl).HasMaxLength(1024).IsRequired();
                rb.Property(x => x.SecondImageUrl).HasMaxLength(1024);
                rb.Property(x => x.StoreName).HasMaxLength(256);
                rb.Property(x => x.DetectedTotalAmount).HasColumnType("decimal(18,2)");
                rb.Property(x => x.Status).HasConversion<int>();
                rb.HasIndex(x => x.HouseId);
                rb.HasIndex(x => x.UploadedByUserId);
                rb.HasIndex(x => x.CreatedAt);
                rb.HasIndex(x => new { x.HouseId, x.UploadedByUserId, x.CreatedAt });

                rb.HasOne(x => x.House)
                  .WithMany()
                  .HasForeignKey(x => x.HouseId)
                  .OnDelete(DeleteBehavior.Cascade);

                rb.HasOne(x => x.UploadedByUser)
                  .WithMany()
                  .HasForeignKey(x => x.UploadedByUserId)
                  .OnDelete(DeleteBehavior.Restrict);

                rb.HasMany(x => x.Items)
                  .WithOne(x => x.Receipt)
                  .HasForeignKey(x => x.ReceiptId)
                  .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<ReceiptItem>(rib =>
            {
                rib.HasQueryFilter(x => x.Receipt.DeletedAt == null);
                rib.Property(x => x.Name).HasMaxLength(256).IsRequired();
                rib.Property(x => x.Price).HasColumnType("decimal(18,2)");
                rib.Property(x => x.Quantity).HasColumnType("decimal(18,2)");
                rib.Property(x => x.LineTotal).HasColumnType("decimal(18,2)");
                rib.Property(x => x.IsAssigned).HasDefaultValue(false);
                rib.Property(x => x.ParticipantUserIdsJson).HasMaxLength(2000);
                rib.Property(x => x.ShareUnitsJson).HasMaxLength(2000);
            });

        }
    }
}
