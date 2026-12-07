using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TuXinh.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Delivery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<short>(
                name: "delivery",
                schema: "listings",
                table: "listings",
                type: "smallint",
                nullable: false,
                defaultValue: (short)0);

            migrationBuilder.AddColumn<string>(
                name: "shipping_fee",
                schema: "listings",
                table: "listings",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "delivery",
                schema: "listings",
                table: "listings");

            migrationBuilder.DropColumn(
                name: "shipping_fee",
                schema: "listings",
                table: "listings");
        }
    }
}
