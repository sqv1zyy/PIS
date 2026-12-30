using Microsoft.EntityFrameworkCore;
using Patentator.Domain.Entities;
using Patentator.Domain.Enums;
using Patentator.Infrastructure.Persistence.Records;

namespace Patentator.Infrastructure.Persistence;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Division> Divisions => Set<Division>();
    public DbSet<User> Users => Set<User>();
    public DbSet<SmsConfirmation> SmsConfirmations => Set<SmsConfirmation>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<NdflPayment> NdflPayments => Set<NdflPayment>();
    public DbSet<GatewayPaymentRecord> GatewayPayments => Set<GatewayPaymentRecord>();
    public DbSet<PatentApplication> PatentApplications => Set<PatentApplication>();
    public DbSet<RevisionRequest> RevisionRequests => Set<RevisionRequest>();
    public DbSet<ApplicationDocument> ApplicationDocuments => Set<ApplicationDocument>();
    public DbSet<StatusHistory> StatusHistory => Set<StatusHistory>();
    public DbSet<Patent> Patents => Set<Patent>();
    public DbSet<TypoCorrectionRequest> TypoCorrectionRequests => Set<TypoCorrectionRequest>();
    public DbSet<ConfigRuleRecord> ConfigRules => Set<ConfigRuleRecord>();
    public DbSet<ConfigEligibleCitizenshipRecord> ConfigEligibleCitizenships => Set<ConfigEligibleCitizenshipRecord>();
    public DbSet<ConfigRequiredDocumentRecord> ConfigRequiredDocuments => Set<ConfigRequiredDocumentRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigureDivisions(modelBuilder);
        ConfigureIdentity(modelBuilder);
        ConfigurePayments(modelBuilder);
        ConfigureApplications(modelBuilder);
        ConfigurePatents(modelBuilder);
        ConfigureRules(modelBuilder);
        SeedInitialData(modelBuilder);
    }

    private static void ConfigureDivisions(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Division>(e =>
        {
            e.ToTable("divisions");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.DivisionType).HasColumnName("division_type").IsRequired();
            e.Property(x => x.Name).HasColumnName("name").IsRequired();
            e.Property(x => x.Address).HasColumnName("address").IsRequired();
            e.Property(x => x.ServicedTerritory).HasColumnName("serviced_territory").IsRequired();
            e.Property(x => x.ServicedCities).HasColumnName("serviced_cities").IsRequired();
            e.Property(x => x.ServicedDistricts).HasColumnName("serviced_districts").IsRequired();
            e.Property(x => x.PatentSeries).HasColumnName("patent_series").IsRequired();
            e.Property(x => x.PatentTerritory).HasColumnName("patent_territory").IsRequired();
        });
    }

    private static void ConfigureIdentity(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(e =>
        {
            e.ToTable("users");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.Phone).HasColumnName("phone").IsRequired();
            e.HasIndex(x => x.Phone).IsUnique();
            e.Property(x => x.Role).HasColumnName("role").HasConversion<string>().IsRequired();
            e.Property(x => x.DivisionId).HasColumnName("division_id").IsRequired(false);
            e.Property(x => x.FullName).HasColumnName("full_name").IsRequired();
            e.Property(x => x.BirthDate).HasColumnName("birth_date").IsRequired();
            e.Property(x => x.Citizenship).HasColumnName("citizenship").IsRequired();
            e.Property(x => x.PassportSeries).HasColumnName("passport_series").IsRequired();
            e.Property(x => x.PassportNumber).HasColumnName("passport_number").IsRequired();
            e.Property(x => x.IsHqs).HasColumnName("is_hqs").IsRequired();
            e.Property(x => x.IsHqsFamily).HasColumnName("is_hqs_family").IsRequired();
            e.Property(x => x.IsResettlement).HasColumnName("is_resettlement").IsRequired();
            e.Property(x => x.IsResettlementFamily).HasColumnName("is_resettlement_family").IsRequired();
            e.Property(x => x.EntryDate).HasColumnName("entry_date").IsRequired();
            e.Property(x => x.StayAddress).HasColumnName("stay_address").IsRequired();
            e.Property(x => x.RegisteredAt).HasColumnName("registered_at").IsRequired();

            e.HasOne<Division>()
                .WithMany()
                .HasForeignKey(x => x.DivisionId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<SmsConfirmation>(e =>
        {
            e.ToTable("sms_confirmations");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            // Nullable FK: SMS code is requested prior to user registration.
            e.Property(x => x.UserId).HasColumnName("user_id").IsRequired(false);
            e.Property(x => x.Phone).HasColumnName("phone").IsRequired();
            e.Property(x => x.Code).HasColumnName("code").IsRequired();
            e.Property(x => x.IsConfirmed).HasColumnName("is_confirmed").IsRequired();
            e.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
            e.Property(x => x.ExpiresAt).HasColumnName("expires_at").IsRequired();
            e.Property(x => x.ConfirmedAt).HasColumnName("confirmed_at").IsRequired(false);

            e.HasOne<User>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Session>(e =>
        {
            e.ToTable("sessions");
            e.HasKey(x => x.TokenHash);
            e.Property(x => x.TokenHash).HasColumnName("token_hash").IsRequired();
            e.Property(x => x.UserId).HasColumnName("user_id").IsRequired();
            e.Property(x => x.Role).HasColumnName("role").HasConversion<string>().IsRequired();
            e.Property(x => x.ExpiresAt).HasColumnName("expires_at").IsRequired();

            e.HasOne<User>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }

    private static void ConfigurePayments(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<NdflPayment>(e =>
        {
            e.ToTable("ndfl_payments");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.ApplicantId).HasColumnName("applicant_id").IsRequired();
            e.Property(x => x.Amount).HasColumnName("amount").IsRequired();
            e.Property(x => x.PaidMonthsCount).HasColumnName("paid_months_count").IsRequired();
            e.Property(x => x.ExternalTxId).HasColumnName("external_tx_id").IsRequired();
            e.Property(x => x.ReceiptNumber).HasColumnName("receipt_number").IsRequired();
            e.Property(x => x.ReceiptFileUrl).HasColumnName("receipt_file_url").IsRequired();
            e.Property(x => x.ReceiptContent).HasColumnName("receipt_content").IsRequired();
            e.Property(x => x.PaymentStatus).HasColumnName("payment_status").HasConversion<string>().IsRequired();
            e.Property(x => x.PaymentDate).HasColumnName("payment_date").IsRequired(false);
            e.Property(x => x.ActiveApplicationId).HasColumnName("active_application_id").IsRequired(false);

            e.HasIndex(x => x.ReceiptNumber)
                .IsUnique()
                .HasFilter("\"receipt_number\" != ''");
            e.HasIndex(x => x.ExternalTxId)
                .IsUnique()
                .HasFilter("\"external_tx_id\" != ''");
            e.HasIndex(x => x.ActiveApplicationId)
                .IsUnique()
                .HasFilter("\"active_application_id\" IS NOT NULL");

            e.HasOne<User>()
                .WithMany()
                .HasForeignKey(x => x.ApplicantId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PatentApplication>()
                .WithMany()
                .HasForeignKey(x => x.ActiveApplicationId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<GatewayPaymentRecord>(e =>
        {
            e.ToTable("gateway_payments");
            e.HasKey(x => x.ExternalTxId);
            e.Property(x => x.ExternalTxId).HasColumnName("external_tx_id").IsRequired();
            e.Property(x => x.PaymentId).HasColumnName("payment_id").IsRequired();
            e.Property(x => x.ApplicantId).HasColumnName("applicant_id").IsRequired();
            e.Property(x => x.Amount).HasColumnName("amount").IsRequired();
            e.Property(x => x.Status).HasColumnName("status").HasConversion<string>().IsRequired();
            e.Property(x => x.ReceiptNumber).HasColumnName("receipt_number").IsRequired();
            e.Property(x => x.ReceiptContent).HasColumnName("receipt_content").IsRequired();
            e.Property(x => x.PaidAt).HasColumnName("paid_at").IsRequired(false);
        });
    }

    private static void ConfigureApplications(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PatentApplication>(e =>
        {
            e.ToTable("patent_applications");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.ApplicantId).HasColumnName("applicant_id").IsRequired();
            // Nullable FK: officer is unassigned while application sits in SUBMITTED queue.
            e.Property(x => x.OfficerId).HasColumnName("officer_id").IsRequired(false);
            e.Property(x => x.NdflPaymentId).HasColumnName("ndfl_payment_id").IsRequired();
            e.Property(x => x.DivisionId).HasColumnName("division_id").IsRequired();
            e.Property(x => x.DivisionType).HasColumnName("division_type").IsRequired();
            e.Property(x => x.DivisionAddress).HasColumnName("division_address").IsRequired();
            e.Property(x => x.EntryDate).HasColumnName("entry_date").IsRequired();
            e.Property(x => x.StayAddress).HasColumnName("stay_address").IsRequired();
            e.Property(x => x.PassportSeries).HasColumnName("passport_series").IsRequired();
            e.Property(x => x.PassportNumber).HasColumnName("passport_number").IsRequired();
            e.Property(x => x.SubmissionDeadline).HasColumnName("submission_deadline").IsRequired();
            e.Property(x => x.CurrentStatus).HasColumnName("current_status").HasConversion<string>().IsRequired();
            e.Property(x => x.IsOverdue).HasColumnName("is_overdue").IsRequired();
            e.Property(x => x.DecisionComment).HasColumnName("decision_comment").IsRequired();
            e.Property(x => x.SubmittedAt).HasColumnName("submitted_at").IsRequired();
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();

            e.HasOne<User>()
                .WithMany()
                .HasForeignKey(x => x.ApplicantId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>()
                .WithMany()
                .HasForeignKey(x => x.OfficerId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<NdflPayment>()
                .WithMany()
                .HasForeignKey(x => x.NdflPaymentId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Division>()
                .WithMany()
                .HasForeignKey(x => x.DivisionId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<RevisionRequest>(e =>
        {
            e.ToTable("revision_requests");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.ApplicationId).HasColumnName("application_id").IsRequired();
            e.Property(x => x.OfficerId).HasColumnName("officer_id").IsRequired();
            e.Property(x => x.RequiredChanges).HasColumnName("required_changes").IsRequired();
            e.Property(x => x.IsResolved).HasColumnName("is_resolved").IsRequired();
            e.Property(x => x.RequestedAt).HasColumnName("requested_at").IsRequired();
            e.Property(x => x.ResolvedAt).HasColumnName("resolved_at").IsRequired(false);

            e.HasOne<PatentApplication>()
                .WithMany()
                .HasForeignKey(x => x.ApplicationId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>()
                .WithMany()
                .HasForeignKey(x => x.OfficerId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ApplicationDocument>(e =>
        {
            e.ToTable("application_documents");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.ApplicationId).HasColumnName("application_id").IsRequired();
            e.Property(x => x.RevisionRequestId).HasColumnName("revision_request_id").IsRequired(false);
            e.Property(x => x.DocType).HasColumnName("doc_type").HasConversion<string>().IsRequired();
            e.Property(x => x.FileName).HasColumnName("file_name").IsRequired();
            e.Property(x => x.FileUrl).HasColumnName("file_url").IsRequired();
            e.Property(x => x.FileContent).HasColumnName("file_content").IsRequired();
            e.Property(x => x.IsVerified).HasColumnName("is_verified").IsRequired();
            e.Property(x => x.UploadedAt).HasColumnName("uploaded_at").IsRequired();

            e.HasOne<PatentApplication>()
                .WithMany()
                .HasForeignKey(x => x.ApplicationId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<RevisionRequest>()
                .WithMany()
                .HasForeignKey(x => x.RevisionRequestId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<StatusHistory>(e =>
        {
            e.ToTable("status_history");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.ApplicationId).HasColumnName("application_id").IsRequired();
            e.Property(x => x.InitiatorId).HasColumnName("initiator_id").IsRequired();
            e.Property(x => x.PreviousStatus).HasColumnName("previous_status").HasConversion<string>().IsRequired(false);
            e.Property(x => x.NewStatus).HasColumnName("new_status").HasConversion<string>().IsRequired();
            e.Property(x => x.Comment).HasColumnName("comment").IsRequired();
            e.Property(x => x.ChangedAt).HasColumnName("changed_at").IsRequired();

            e.HasOne<PatentApplication>()
                .WithMany()
                .HasForeignKey(x => x.ApplicationId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>()
                .WithMany()
                .HasForeignKey(x => x.InitiatorId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigurePatents(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Patent>(e =>
        {
            e.ToTable("patents");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.ApplicationId).HasColumnName("application_id").IsRequired();
            e.HasIndex(x => x.ApplicationId).IsUnique();
            e.Property(x => x.ApplicantId).HasColumnName("applicant_id").IsRequired();
            e.Property(x => x.IssuedOfficerId).HasColumnName("issued_officer_id").IsRequired();
            e.Property(x => x.Series).HasColumnName("series").IsRequired();
            e.Property(x => x.Number).HasColumnName("number").IsRequired();
            e.HasIndex(x => x.Number).IsUnique();
            e.Property(x => x.FullName).HasColumnName("full_name").IsRequired();
            e.Property(x => x.BirthDate).HasColumnName("birth_date").IsRequired();
            e.Property(x => x.Citizenship).HasColumnName("citizenship").IsRequired();
            e.Property(x => x.PassportData).HasColumnName("passport_data").IsRequired();
            e.Property(x => x.Territory).HasColumnName("territory").IsRequired();
            e.Property(x => x.IssueDate).HasColumnName("issue_date").IsRequired();
            e.Property(x => x.PickupDeadline).HasColumnName("pickup_deadline").IsRequired();
            e.Property(x => x.PickedUpAt).HasColumnName("picked_up_at").IsRequired(false);
            e.Property(x => x.IsVerifiedByApplicant).HasColumnName("is_verified_by_applicant").IsRequired();
            e.Property(x => x.IsDataCorrect).HasColumnName("is_data_correct").IsRequired();

            e.HasOne<PatentApplication>()
                .WithMany()
                .HasForeignKey(x => x.ApplicationId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>()
                .WithMany()
                .HasForeignKey(x => x.ApplicantId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>()
                .WithMany()
                .HasForeignKey(x => x.IssuedOfficerId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<TypoCorrectionRequest>(e =>
        {
            e.ToTable("typo_correction_requests");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.PatentId).HasColumnName("patent_id").IsRequired();
            e.Property(x => x.ApplicantId).HasColumnName("applicant_id").IsRequired();
            // Nullable FK: officer is unassigned while typo request is in NEW status.
            e.Property(x => x.OfficerId).HasColumnName("officer_id").IsRequired(false);
            e.Property(x => x.FieldName).HasColumnName("field_name").IsRequired();
            e.Property(x => x.CurrentValue).HasColumnName("current_value").IsRequired();
            e.Property(x => x.ExpectedValue).HasColumnName("expected_value").IsRequired();
            e.Property(x => x.TypoDescription).HasColumnName("typo_description").IsRequired();
            e.Property(x => x.Status).HasColumnName("status").HasConversion<string>().IsRequired();
            e.Property(x => x.OfficerResponse).HasColumnName("officer_response").IsRequired();
            e.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
            e.Property(x => x.ResolvedAt).HasColumnName("resolved_at").IsRequired(false);

            e.HasOne<Patent>()
                .WithMany()
                .HasForeignKey(x => x.PatentId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>()
                .WithMany()
                .HasForeignKey(x => x.ApplicantId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>()
                .WithMany()
                .HasForeignKey(x => x.OfficerId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureRules(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ConfigRuleRecord>(e =>
        {
            e.ToTable("config_rules");
            e.HasKey(x => x.RuleKey);
            e.Property(x => x.RuleKey).HasColumnName("rule_key");
            e.Property(x => x.RuleValue).HasColumnName("rule_value").IsRequired();
        });

        modelBuilder.Entity<ConfigEligibleCitizenshipRecord>(e =>
        {
            e.ToTable("config_eligible_citizenships");
            e.HasKey(x => x.CountryName);
            e.Property(x => x.CountryName).HasColumnName("country_name");
        });

        modelBuilder.Entity<ConfigRequiredDocumentRecord>(e =>
        {
            e.ToTable("config_required_documents");
            e.HasKey(x => x.DocType);
            e.Property(x => x.DocType).HasColumnName("doc_type").HasConversion<string>();
            e.Property(x => x.Label).HasColumnName("label").IsRequired();
            e.Property(x => x.SortOrder).HasColumnName("sort_order").IsRequired();
        });
    }

    private static void SeedInitialData(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Division>().HasData(
            new Division
            {
                Id = 1,
                DivisionType = "Подразделение МВД",
                Name = "ОВМ УМВД по г. Тюмени",
                Address = "г. Тюмень, ул. Республики, д. 55",
                ServicedTerritory = "Тюмень, Центральный, Калининский, Ленинский, Восточный",
                ServicedCities = "Тюмень",
                ServicedDistricts = "Тюмень:Центральный, Тюмень:Калининский, Тюмень:Ленинский, Тюмень:Восточный",
                PatentSeries = "72",
                PatentTerritory = "Тюменская область"
            },
            new Division
            {
                Id = 2,
                DivisionType = "ФГУП ПВС МВД России",
                Name = "Филиал ФГУП ПВС МВД России по Тюменской области",
                Address = "г. Тюмень, ул. 50 лет Октября, д. 63",
                ServicedTerritory = "Тюмень, Тюменская область, Тобольск, Ишим, Ялуторовск",
                ServicedCities = "Тюмень, Тобольск, Ишим, Ялуторовск",
                ServicedDistricts = "Тюмень:Центральный, Тюмень:Калининский, Тюмень:Ленинский, Тюмень:Восточный",
                PatentSeries = "72",
                PatentTerritory = "Тюменская область"
            });

        var seedDate = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        modelBuilder.Entity<User>().HasData(
            new User
            {
                Id = 1,
                Phone = "+79001110001",
                Role = Role.OFFICER,
                DivisionId = 1,
                FullName = "Сергеев Виктор Николаевич",
                BirthDate = new DateOnly(1985, 4, 12),
                Citizenship = "Россия",
                PassportSeries = "7105",
                PassportNumber = "112233",
                IsHqs = false,
                IsHqsFamily = false,
                IsResettlement = false,
                IsResettlementFamily = false,
                EntryDate = new DateOnly(2020, 1, 1),
                StayAddress = "г. Тюмень, ул. Республики, д. 55",
                RegisteredAt = seedDate
            },
            new User
            {
                Id = 2,
                Phone = "+79001110002",
                Role = Role.OFFICER,
                DivisionId = 2,
                FullName = "Ковалева Анна Петровна",
                BirthDate = new DateOnly(1990, 9, 23),
                Citizenship = "Россия",
                PassportSeries = "7110",
                PassportNumber = "445566",
                IsHqs = false,
                IsHqsFamily = false,
                IsResettlement = false,
                IsResettlementFamily = false,
                EntryDate = new DateOnly(2020, 1, 1),
                StayAddress = "г. Тюмень, ул. 50 лет Октября, д. 63",
                RegisteredAt = seedDate
            });

        modelBuilder.Entity<ConfigRuleRecord>().HasData(
            new ConfigRuleRecord { RuleKey = "submission_deadline_days", RuleValue = "30" },
            new ConfigRuleRecord { RuleKey = "pickup_deadline_days", RuleValue = "45" },
            new ConfigRuleRecord { RuleKey = "ndfl_monthly_rate", RuleValue = "6500" },
            new ConfigRuleRecord { RuleKey = "max_paid_months", RuleValue = "12" });

        modelBuilder.Entity<ConfigEligibleCitizenshipRecord>().HasData(
            new ConfigEligibleCitizenshipRecord { CountryName = "Азербайджан" },
            new ConfigEligibleCitizenshipRecord { CountryName = "Таджикистан" },
            new ConfigEligibleCitizenshipRecord { CountryName = "Узбекистан" },
            new ConfigEligibleCitizenshipRecord { CountryName = "Молдова" },
            new ConfigEligibleCitizenshipRecord { CountryName = "Украина" });

        modelBuilder.Entity<ConfigRequiredDocumentRecord>().HasData(
            new ConfigRequiredDocumentRecord
            {
                DocType = DocumentType.PASSPORT_TRANSLATION,
                Label = "Нотариальный перевод паспорта",
                SortOrder = 1
            },
            new ConfigRequiredDocumentRecord
            {
                DocType = DocumentType.MIGRATION_CARD,
                Label = "Миграционная карта",
                SortOrder = 2
            },
            new ConfigRequiredDocumentRecord
            {
                DocType = DocumentType.MEDICAL_CERTIFICATE,
                Label = "Медицинская справка",
                SortOrder = 3
            },
            new ConfigRequiredDocumentRecord
            {
                DocType = DocumentType.LANGUAGE_CERTIFICATE,
                Label = "Сертификат о знании русского языка",
                SortOrder = 4
            },
            new ConfigRequiredDocumentRecord
            {
                DocType = DocumentType.NDFL_RECEIPT,
                Label = "Квитанция об уплате аванса НДФЛ",
                SortOrder = 5
            });
    }
}
