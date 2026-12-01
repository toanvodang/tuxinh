using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TuXinh.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Moderation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "admin");

            migrationBuilder.EnsureSchema(
                name: "content");

            migrationBuilder.AddColumn<bool>(
                name: "manual_override",
                schema: "catalog",
                table: "wards",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "admin_role",
                schema: "users",
                table: "users",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "lock_reason",
                schema: "users",
                table: "users",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "locked_at",
                schema: "users",
                table: "users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "locked_until",
                schema: "users",
                table: "users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<List<string>>(
                name: "recovery_code_hashes",
                schema: "users",
                table: "users",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'::text[]");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "totp_enabled_at",
                schema: "users",
                table: "users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "totp_last_step",
                schema: "users",
                table: "users",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "totp_secret",
                schema: "users",
                table: "users",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "mfa_at",
                schema: "users",
                table: "user_sessions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "hold_reason",
                schema: "listings",
                table: "listings",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<List<string>>(
                name: "review_flags",
                schema: "listings",
                table: "listings",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'::text[]");

            migrationBuilder.CreateTable(
                name: "audit_log",
                schema: "admin",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    action = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    target_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    target_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    before = table.Column<string>(type: "jsonb", nullable: true),
                    after = table.Column<string>(type: "jsonb", nullable: true),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ip = table.Column<string>(type: "character varying(45)", maxLength: 45, nullable: true),
                    user_agent = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_audit_log", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "banned_keywords",
                schema: "listings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    phrase = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    normalized = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    severity = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    note = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_banned_keywords", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "banners",
                schema: "content",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    image_key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    width = table.Column<int>(type: "integer", nullable: false),
                    height = table.Column<int>(type: "integer", nullable: false),
                    link_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    placement = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_banners", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "data_protection_keys",
                schema: "infra",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    friendly_name = table.Column<string>(type: "text", nullable: true),
                    xml = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_data_protection_keys", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "menu_items",
                schema: "content",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    location = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    label = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_menu_items", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "pages",
                schema: "content",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    slug = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    title = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    legal_document = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    current_version = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pages", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "reports",
                schema: "listings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    listing_id = table.Column<Guid>(type: "uuid", nullable: true),
                    seller_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reporter_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ip = table.Column<string>(type: "character varying(45)", maxLength: 45, nullable: true),
                    resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    resolved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    resolution = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reports", x => x.id);
                    table.ForeignKey(
                        name: "fk_reports_listings_listing_id",
                        column: x => x.listing_id,
                        principalSchema: "listings",
                        principalTable: "listings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "page_versions",
                schema: "content",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    page_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    title = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    body = table.Column<string>(type: "character varying(100000)", maxLength: 100000, nullable: false),
                    change_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    consent_version = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    published_by = table.Column<Guid>(type: "uuid", nullable: false),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_page_versions", x => x.id);
                    table.ForeignKey(
                        name: "fk_page_versions_pages_page_id",
                        column: x => x.page_id,
                        principalSchema: "content",
                        principalTable: "pages",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_users_admin_role",
                schema: "users",
                table: "users",
                column: "admin_role",
                filter: "admin_role IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_users_locked_until",
                schema: "users",
                table: "users",
                column: "locked_until",
                filter: "status = 'Locked' AND locked_until IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_listings_pending",
                schema: "listings",
                table: "listings",
                columns: new[] { "updated_at", "seq" },
                filter: "status = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "ix_listings_suspended",
                schema: "listings",
                table: "listings",
                column: "seller_id",
                filter: "status = 'Suspended'");

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_actor_id_id",
                schema: "admin",
                table: "audit_log",
                columns: new[] { "actor_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_at",
                schema: "admin",
                table: "audit_log",
                column: "at");

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_target_type_target_id_id",
                schema: "admin",
                table: "audit_log",
                columns: new[] { "target_type", "target_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_banned_keywords_normalized",
                schema: "listings",
                table: "banned_keywords",
                column: "normalized",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_banners_placement_sort_order",
                schema: "content",
                table: "banners",
                columns: new[] { "placement", "sort_order" });

            migrationBuilder.CreateIndex(
                name: "ix_menu_items_location_sort_order",
                schema: "content",
                table: "menu_items",
                columns: new[] { "location", "sort_order" });

            migrationBuilder.CreateIndex(
                name: "ix_page_versions_page_id_version",
                schema: "content",
                table: "page_versions",
                columns: new[] { "page_id", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pages_legal_document",
                schema: "content",
                table: "pages",
                column: "legal_document",
                unique: true,
                filter: "legal_document IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_pages_slug",
                schema: "content",
                table: "pages",
                column: "slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_reports_listing_id_status",
                schema: "listings",
                table: "reports",
                columns: new[] { "listing_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_reports_reporter_id_created_at",
                schema: "listings",
                table: "reports",
                columns: new[] { "reporter_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_reports_seller_id_created_at",
                schema: "listings",
                table: "reports",
                columns: new[] { "seller_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_reports_status_created_at",
                schema: "listings",
                table: "reports",
                columns: new[] { "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ux_reports_open_listing",
                schema: "listings",
                table: "reports",
                columns: new[] { "reporter_id", "listing_id" },
                unique: true,
                filter: "status = 'Open' AND listing_id IS NOT NULL")
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ux_reports_open_seller",
                schema: "listings",
                table: "reports",
                columns: new[] { "reporter_id", "seller_id" },
                unique: true,
                filter: "status = 'Open' AND listing_id IS NULL");

            // Nhật ký quản trị chỉ thêm (mục 7.4): chặn sửa / xoá / truncate ngay trong DB, kể cả câu lệnh chạy tay.
            // Production nên chạy ứng dụng bằng role không phải chủ bảng (chủ bảng tắt được trigger).
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION admin.audit_log_append_only() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'admin.audit_log chỉ được thêm, không được sửa hoặc xoá';
                END $$;

                CREATE TRIGGER trg_audit_log_no_update_delete
                    BEFORE UPDATE OR DELETE ON admin.audit_log
                    FOR EACH ROW EXECUTE FUNCTION admin.audit_log_append_only();

                CREATE TRIGGER trg_audit_log_no_truncate
                    BEFORE TRUNCATE ON admin.audit_log
                    FOR EACH STATEMENT EXECUTE FUNCTION admin.audit_log_append_only();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_audit_log_no_truncate ON admin.audit_log;
                DROP TRIGGER IF EXISTS trg_audit_log_no_update_delete ON admin.audit_log;
                DROP FUNCTION IF EXISTS admin.audit_log_append_only();
                """);

            migrationBuilder.DropTable(
                name: "audit_log",
                schema: "admin");

            migrationBuilder.DropTable(
                name: "banned_keywords",
                schema: "listings");

            migrationBuilder.DropTable(
                name: "banners",
                schema: "content");

            migrationBuilder.DropTable(
                name: "data_protection_keys",
                schema: "infra");

            migrationBuilder.DropTable(
                name: "menu_items",
                schema: "content");

            migrationBuilder.DropTable(
                name: "page_versions",
                schema: "content");

            migrationBuilder.DropTable(
                name: "reports",
                schema: "listings");

            migrationBuilder.DropTable(
                name: "pages",
                schema: "content");

            migrationBuilder.DropIndex(
                name: "ix_users_admin_role",
                schema: "users",
                table: "users");

            migrationBuilder.DropIndex(
                name: "ix_users_locked_until",
                schema: "users",
                table: "users");

            migrationBuilder.DropIndex(
                name: "ix_listings_pending",
                schema: "listings",
                table: "listings");

            migrationBuilder.DropIndex(
                name: "ix_listings_suspended",
                schema: "listings",
                table: "listings");

            migrationBuilder.DropColumn(
                name: "manual_override",
                schema: "catalog",
                table: "wards");

            migrationBuilder.DropColumn(
                name: "admin_role",
                schema: "users",
                table: "users");

            migrationBuilder.DropColumn(
                name: "lock_reason",
                schema: "users",
                table: "users");

            migrationBuilder.DropColumn(
                name: "locked_at",
                schema: "users",
                table: "users");

            migrationBuilder.DropColumn(
                name: "locked_until",
                schema: "users",
                table: "users");

            migrationBuilder.DropColumn(
                name: "recovery_code_hashes",
                schema: "users",
                table: "users");

            migrationBuilder.DropColumn(
                name: "totp_enabled_at",
                schema: "users",
                table: "users");

            migrationBuilder.DropColumn(
                name: "totp_last_step",
                schema: "users",
                table: "users");

            migrationBuilder.DropColumn(
                name: "totp_secret",
                schema: "users",
                table: "users");

            migrationBuilder.DropColumn(
                name: "mfa_at",
                schema: "users",
                table: "user_sessions");

            migrationBuilder.DropColumn(
                name: "hold_reason",
                schema: "listings",
                table: "listings");

            migrationBuilder.DropColumn(
                name: "review_flags",
                schema: "listings",
                table: "listings");
        }
    }
}
