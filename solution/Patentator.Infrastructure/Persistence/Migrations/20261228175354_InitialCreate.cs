using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Patentator.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "config_eligible_citizenships",
                columns: table => new
                {
                    country_name = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_config_eligible_citizenships", x => x.country_name);
                });

            migrationBuilder.CreateTable(
                name: "config_required_documents",
                columns: table => new
                {
                    doc_type = table.Column<string>(type: "TEXT", nullable: false),
                    label = table.Column<string>(type: "TEXT", nullable: false),
                    sort_order = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_config_required_documents", x => x.doc_type);
                });

            migrationBuilder.CreateTable(
                name: "config_rules",
                columns: table => new
                {
                    rule_key = table.Column<string>(type: "TEXT", nullable: false),
                    rule_value = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_config_rules", x => x.rule_key);
                });

            migrationBuilder.CreateTable(
                name: "divisions",
                columns: table => new
                {
                    id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    division_type = table.Column<string>(type: "TEXT", nullable: false),
                    name = table.Column<string>(type: "TEXT", nullable: false),
                    address = table.Column<string>(type: "TEXT", nullable: false),
                    serviced_territory = table.Column<string>(type: "TEXT", nullable: false),
                    serviced_cities = table.Column<string>(type: "TEXT", nullable: false),
                    serviced_districts = table.Column<string>(type: "TEXT", nullable: false),
                    patent_series = table.Column<string>(type: "TEXT", nullable: false),
                    patent_territory = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_divisions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "gateway_payments",
                columns: table => new
                {
                    external_tx_id = table.Column<string>(type: "TEXT", nullable: false),
                    payment_id = table.Column<int>(type: "INTEGER", nullable: false),
                    applicant_id = table.Column<int>(type: "INTEGER", nullable: false),
                    amount = table.Column<decimal>(type: "TEXT", nullable: false),
                    status = table.Column<string>(type: "TEXT", nullable: false),
                    receipt_number = table.Column<string>(type: "TEXT", nullable: false),
                    receipt_content = table.Column<byte[]>(type: "BLOB", nullable: false),
                    paid_at = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gateway_payments", x => x.external_tx_id);
                });

            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    phone = table.Column<string>(type: "TEXT", nullable: false),
                    role = table.Column<string>(type: "TEXT", nullable: false),
                    division_id = table.Column<int>(type: "INTEGER", nullable: true),
                    full_name = table.Column<string>(type: "TEXT", nullable: false),
                    birth_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    citizenship = table.Column<string>(type: "TEXT", nullable: false),
                    passport_series = table.Column<string>(type: "TEXT", nullable: false),
                    passport_number = table.Column<string>(type: "TEXT", nullable: false),
                    is_hqs = table.Column<bool>(type: "INTEGER", nullable: false),
                    is_hqs_family = table.Column<bool>(type: "INTEGER", nullable: false),
                    is_resettlement = table.Column<bool>(type: "INTEGER", nullable: false),
                    is_resettlement_family = table.Column<bool>(type: "INTEGER", nullable: false),
                    entry_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    stay_address = table.Column<string>(type: "TEXT", nullable: false),
                    registered_at = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_users", x => x.id);
                    table.ForeignKey(
                        name: "FK_users_divisions_division_id",
                        column: x => x.division_id,
                        principalTable: "divisions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ndfl_payments",
                columns: table => new
                {
                    id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    applicant_id = table.Column<int>(type: "INTEGER", nullable: false),
                    amount = table.Column<decimal>(type: "TEXT", nullable: false),
                    paid_months_count = table.Column<int>(type: "INTEGER", nullable: false),
                    external_tx_id = table.Column<string>(type: "TEXT", nullable: false),
                    receipt_number = table.Column<string>(type: "TEXT", nullable: false),
                    receipt_file_url = table.Column<string>(type: "TEXT", nullable: false),
                    payment_status = table.Column<string>(type: "TEXT", nullable: false),
                    payment_date = table.Column<DateTime>(type: "TEXT", nullable: true),
                    active_application_id = table.Column<int>(type: "INTEGER", nullable: true),
                    receipt_content = table.Column<byte[]>(type: "BLOB", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ndfl_payments", x => x.id);
                    table.ForeignKey(
                        name: "FK_ndfl_payments_users_applicant_id",
                        column: x => x.applicant_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "sessions",
                columns: table => new
                {
                    token_hash = table.Column<string>(type: "TEXT", nullable: false),
                    user_id = table.Column<int>(type: "INTEGER", nullable: false),
                    role = table.Column<string>(type: "TEXT", nullable: false),
                    expires_at = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sessions", x => x.token_hash);
                    table.ForeignKey(
                        name: "FK_sessions_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "sms_confirmations",
                columns: table => new
                {
                    id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    user_id = table.Column<int>(type: "INTEGER", nullable: true),
                    phone = table.Column<string>(type: "TEXT", nullable: false),
                    code = table.Column<string>(type: "TEXT", nullable: false),
                    is_confirmed = table.Column<bool>(type: "INTEGER", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    expires_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    confirmed_at = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sms_confirmations", x => x.id);
                    table.ForeignKey(
                        name: "FK_sms_confirmations_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "patent_applications",
                columns: table => new
                {
                    id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    applicant_id = table.Column<int>(type: "INTEGER", nullable: false),
                    officer_id = table.Column<int>(type: "INTEGER", nullable: true),
                    ndfl_payment_id = table.Column<int>(type: "INTEGER", nullable: false),
                    division_id = table.Column<int>(type: "INTEGER", nullable: false),
                    division_type = table.Column<string>(type: "TEXT", nullable: false),
                    division_address = table.Column<string>(type: "TEXT", nullable: false),
                    entry_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    stay_address = table.Column<string>(type: "TEXT", nullable: false),
                    passport_series = table.Column<string>(type: "TEXT", nullable: false),
                    passport_number = table.Column<string>(type: "TEXT", nullable: false),
                    submission_deadline = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    current_status = table.Column<string>(type: "TEXT", nullable: false),
                    is_overdue = table.Column<bool>(type: "INTEGER", nullable: false),
                    decision_comment = table.Column<string>(type: "TEXT", nullable: false),
                    submitted_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    updated_at = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_patent_applications", x => x.id);
                    table.ForeignKey(
                        name: "FK_patent_applications_divisions_division_id",
                        column: x => x.division_id,
                        principalTable: "divisions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_patent_applications_ndfl_payments_ndfl_payment_id",
                        column: x => x.ndfl_payment_id,
                        principalTable: "ndfl_payments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_patent_applications_users_applicant_id",
                        column: x => x.applicant_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_patent_applications_users_officer_id",
                        column: x => x.officer_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "patents",
                columns: table => new
                {
                    id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    application_id = table.Column<int>(type: "INTEGER", nullable: false),
                    applicant_id = table.Column<int>(type: "INTEGER", nullable: false),
                    issued_officer_id = table.Column<int>(type: "INTEGER", nullable: false),
                    series = table.Column<string>(type: "TEXT", nullable: false),
                    number = table.Column<string>(type: "TEXT", nullable: false),
                    full_name = table.Column<string>(type: "TEXT", nullable: false),
                    birth_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    citizenship = table.Column<string>(type: "TEXT", nullable: false),
                    passport_data = table.Column<string>(type: "TEXT", nullable: false),
                    territory = table.Column<string>(type: "TEXT", nullable: false),
                    issue_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    pickup_deadline = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    picked_up_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    is_verified_by_applicant = table.Column<bool>(type: "INTEGER", nullable: false),
                    is_data_correct = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_patents", x => x.id);
                    table.ForeignKey(
                        name: "FK_patents_patent_applications_application_id",
                        column: x => x.application_id,
                        principalTable: "patent_applications",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_patents_users_applicant_id",
                        column: x => x.applicant_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_patents_users_issued_officer_id",
                        column: x => x.issued_officer_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "revision_requests",
                columns: table => new
                {
                    id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    application_id = table.Column<int>(type: "INTEGER", nullable: false),
                    officer_id = table.Column<int>(type: "INTEGER", nullable: false),
                    required_changes = table.Column<string>(type: "TEXT", nullable: false),
                    is_resolved = table.Column<bool>(type: "INTEGER", nullable: false),
                    requested_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    resolved_at = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_revision_requests", x => x.id);
                    table.ForeignKey(
                        name: "FK_revision_requests_patent_applications_application_id",
                        column: x => x.application_id,
                        principalTable: "patent_applications",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_revision_requests_users_officer_id",
                        column: x => x.officer_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "status_history",
                columns: table => new
                {
                    id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    application_id = table.Column<int>(type: "INTEGER", nullable: false),
                    initiator_id = table.Column<int>(type: "INTEGER", nullable: false),
                    previous_status = table.Column<string>(type: "TEXT", nullable: true),
                    new_status = table.Column<string>(type: "TEXT", nullable: false),
                    comment = table.Column<string>(type: "TEXT", nullable: false),
                    changed_at = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_status_history", x => x.id);
                    table.ForeignKey(
                        name: "FK_status_history_patent_applications_application_id",
                        column: x => x.application_id,
                        principalTable: "patent_applications",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_status_history_users_initiator_id",
                        column: x => x.initiator_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "typo_correction_requests",
                columns: table => new
                {
                    id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    patent_id = table.Column<int>(type: "INTEGER", nullable: false),
                    applicant_id = table.Column<int>(type: "INTEGER", nullable: false),
                    officer_id = table.Column<int>(type: "INTEGER", nullable: true),
                    field_name = table.Column<string>(type: "TEXT", nullable: false),
                    current_value = table.Column<string>(type: "TEXT", nullable: false),
                    expected_value = table.Column<string>(type: "TEXT", nullable: false),
                    typo_description = table.Column<string>(type: "TEXT", nullable: false),
                    status = table.Column<string>(type: "TEXT", nullable: false),
                    officer_response = table.Column<string>(type: "TEXT", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    resolved_at = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_typo_correction_requests", x => x.id);
                    table.ForeignKey(
                        name: "FK_typo_correction_requests_patents_patent_id",
                        column: x => x.patent_id,
                        principalTable: "patents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_typo_correction_requests_users_applicant_id",
                        column: x => x.applicant_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_typo_correction_requests_users_officer_id",
                        column: x => x.officer_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "application_documents",
                columns: table => new
                {
                    id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    application_id = table.Column<int>(type: "INTEGER", nullable: false),
                    revision_request_id = table.Column<int>(type: "INTEGER", nullable: true),
                    doc_type = table.Column<string>(type: "TEXT", nullable: false),
                    file_name = table.Column<string>(type: "TEXT", nullable: false),
                    file_url = table.Column<string>(type: "TEXT", nullable: false),
                    is_verified = table.Column<bool>(type: "INTEGER", nullable: false),
                    uploaded_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    file_content = table.Column<byte[]>(type: "BLOB", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_application_documents", x => x.id);
                    table.ForeignKey(
                        name: "FK_application_documents_patent_applications_application_id",
                        column: x => x.application_id,
                        principalTable: "patent_applications",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_application_documents_revision_requests_revision_request_id",
                        column: x => x.revision_request_id,
                        principalTable: "revision_requests",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "config_eligible_citizenships",
                column: "country_name",
                values: new object[]
                {
                    "Азербайджан",
                    "Молдова",
                    "Таджикистан",
                    "Узбекистан",
                    "Украина"
                });

            migrationBuilder.InsertData(
                table: "config_required_documents",
                columns: new[] { "doc_type", "label", "sort_order" },
                values: new object[,]
                {
                    { "LANGUAGE_CERTIFICATE", "Сертификат о знании русского языка", 4 },
                    { "MEDICAL_CERTIFICATE", "Медицинская справка", 3 },
                    { "MIGRATION_CARD", "Миграционная карта", 2 },
                    { "NDFL_RECEIPT", "Квитанция об уплате аванса НДФЛ", 5 },
                    { "PASSPORT_TRANSLATION", "Нотариальный перевод паспорта", 1 }
                });

            migrationBuilder.InsertData(
                table: "config_rules",
                columns: new[] { "rule_key", "rule_value" },
                values: new object[,]
                {
                    { "max_paid_months", "12" },
                    { "ndfl_monthly_rate", "6500" },
                    { "pickup_deadline_days", "45" },
                    { "submission_deadline_days", "30" }
                });

            migrationBuilder.InsertData(
                table: "divisions",
                columns: new[] { "id", "address", "division_type", "name", "patent_series", "patent_territory", "serviced_cities", "serviced_districts", "serviced_territory" },
                values: new object[,]
                {
                    { 1, "г. Тюмень, ул. Республики, д. 55", "Подразделение МВД", "ОВМ УМВД по г. Тюмени", "72", "Тюменская область", "Тюмень", "Центральный, Калининский, Ленинский, Восточный", "Тюмень, Центральный, Калининский, Ленинский, Восточный" },
                    { 2, "г. Тюмень, ул. 50 лет Октября, д. 63", "ФГУП ПВС МВД России", "Филиал ФГУП ПВС МВД России по Тюменской области", "72", "Тюменская область", "Тюмень, Тобольск, Ишим, Ялуторовск", "Центральный, Калининский, Ленинский, Восточный", "Тюмень, Тюменская область, Тобольск, Ишим, Ялуторовск" }
                });

            migrationBuilder.InsertData(
                table: "users",
                columns: new[] { "id", "birth_date", "citizenship", "division_id", "entry_date", "full_name", "is_hqs", "is_hqs_family", "is_resettlement", "is_resettlement_family", "passport_number", "passport_series", "phone", "registered_at", "role", "stay_address" },
                values: new object[,]
                {
                    { 1, new DateOnly(1985, 4, 12), "Россия", 1, new DateOnly(2020, 1, 1), "Сергеев Виктор Николаевич", false, false, false, false, "112233", "7105", "+79001110001", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), "OFFICER", "г. Тюмень, ул. Республики, д. 55" },
                    { 2, new DateOnly(1990, 9, 23), "Россия", 2, new DateOnly(2020, 1, 1), "Ковалева Анна Петровна", false, false, false, false, "445566", "7110", "+79001110002", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), "OFFICER", "г. Тюмень, ул. 50 лет Октября, д. 63" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_application_documents_application_id",
                table: "application_documents",
                column: "application_id");

            migrationBuilder.CreateIndex(
                name: "IX_application_documents_revision_request_id",
                table: "application_documents",
                column: "revision_request_id");

            migrationBuilder.CreateIndex(
                name: "IX_ndfl_payments_applicant_id",
                table: "ndfl_payments",
                column: "applicant_id");

            migrationBuilder.CreateIndex(
                name: "IX_ndfl_payments_external_tx_id",
                table: "ndfl_payments",
                column: "external_tx_id",
                unique: true,
                filter: "\"external_tx_id\" != ''");

            migrationBuilder.CreateIndex(
                name: "IX_ndfl_payments_receipt_number",
                table: "ndfl_payments",
                column: "receipt_number",
                unique: true,
                filter: "\"receipt_number\" != ''");

            migrationBuilder.CreateIndex(
                name: "IX_patent_applications_applicant_id",
                table: "patent_applications",
                column: "applicant_id");

            migrationBuilder.CreateIndex(
                name: "IX_patent_applications_division_id",
                table: "patent_applications",
                column: "division_id");

            migrationBuilder.CreateIndex(
                name: "IX_patent_applications_ndfl_payment_id",
                table: "patent_applications",
                column: "ndfl_payment_id");

            migrationBuilder.CreateIndex(
                name: "IX_patent_applications_officer_id",
                table: "patent_applications",
                column: "officer_id");

            migrationBuilder.CreateIndex(
                name: "IX_patents_applicant_id",
                table: "patents",
                column: "applicant_id");

            migrationBuilder.CreateIndex(
                name: "IX_patents_application_id",
                table: "patents",
                column: "application_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_patents_issued_officer_id",
                table: "patents",
                column: "issued_officer_id");

            migrationBuilder.CreateIndex(
                name: "IX_patents_number",
                table: "patents",
                column: "number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_revision_requests_application_id",
                table: "revision_requests",
                column: "application_id");

            migrationBuilder.CreateIndex(
                name: "IX_revision_requests_officer_id",
                table: "revision_requests",
                column: "officer_id");

            migrationBuilder.CreateIndex(
                name: "IX_sessions_user_id",
                table: "sessions",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_sms_confirmations_user_id",
                table: "sms_confirmations",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_status_history_application_id",
                table: "status_history",
                column: "application_id");

            migrationBuilder.CreateIndex(
                name: "IX_status_history_initiator_id",
                table: "status_history",
                column: "initiator_id");

            migrationBuilder.CreateIndex(
                name: "IX_typo_correction_requests_applicant_id",
                table: "typo_correction_requests",
                column: "applicant_id");

            migrationBuilder.CreateIndex(
                name: "IX_typo_correction_requests_officer_id",
                table: "typo_correction_requests",
                column: "officer_id");

            migrationBuilder.CreateIndex(
                name: "IX_typo_correction_requests_patent_id",
                table: "typo_correction_requests",
                column: "patent_id");

            migrationBuilder.CreateIndex(
                name: "IX_users_division_id",
                table: "users",
                column: "division_id");

            migrationBuilder.CreateIndex(
                name: "IX_users_phone",
                table: "users",
                column: "phone",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "application_documents");

            migrationBuilder.DropTable(
                name: "config_eligible_citizenships");

            migrationBuilder.DropTable(
                name: "config_required_documents");

            migrationBuilder.DropTable(
                name: "config_rules");

            migrationBuilder.DropTable(
                name: "gateway_payments");

            migrationBuilder.DropTable(
                name: "sessions");

            migrationBuilder.DropTable(
                name: "sms_confirmations");

            migrationBuilder.DropTable(
                name: "status_history");

            migrationBuilder.DropTable(
                name: "typo_correction_requests");

            migrationBuilder.DropTable(
                name: "revision_requests");

            migrationBuilder.DropTable(
                name: "patents");

            migrationBuilder.DropTable(
                name: "patent_applications");

            migrationBuilder.DropTable(
                name: "ndfl_payments");

            migrationBuilder.DropTable(
                name: "users");

            migrationBuilder.DropTable(
                name: "divisions");
        }
    }
}
