using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TuXinh.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Stats : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "search_terms_daily",
                schema: "listings",
                columns: table => new
                {
                    day = table.Column<DateOnly>(type: "date", nullable: false),
                    term_key = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    term = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    searches = table.Column<int>(type: "integer", nullable: false),
                    zero_results = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_search_terms_daily", x => new { x.day, x.term_key });
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "search_terms_daily",
                schema: "listings");
        }
    }
}
