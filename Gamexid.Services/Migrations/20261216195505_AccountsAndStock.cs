using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gamexid.Services.Migrations
{
    /// <inheritdoc />
    public partial class AccountsAndStock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Attempts",
                table: "Users",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "Challenge",
                table: "Users",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "CodeExpiry",
                table: "Users",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Confirmed",
                table: "Users",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "Failures",
                table: "Users",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<long>(
                name: "LastStep",
                table: "Users",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<DateTime>(
                name: "LinkExpiry",
                table: "Users",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LinkHash",
                table: "Users",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "LockedUntil",
                table: "Users",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProtectedCode",
                table: "Users",
                type: "longtext",
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "ProtectedTotp",
                table: "Users",
                type: "longtext",
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<Guid>(
                name: "Revision",
                table: "Users",
                type: "char(36)",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                collation: "ascii_general_ci");

            migrationBuilder.AddColumn<Guid>(
                name: "SessionVersion",
                table: "Users",
                type: "char(36)",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                collation: "ascii_general_ci");

            migrationBuilder.AddColumn<int>(
                name: "InTransitTo",
                table: "SerializedUnits",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OrderItemId",
                table: "SerializedUnits",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "Revision",
                table: "SerializedUnits",
                type: "char(36)",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                collation: "ascii_general_ci");

            migrationBuilder.AddColumn<DateTime>(
                name: "ScannedDate",
                table: "SerializedUnits",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "LoginEvents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    UserId = table.Column<int>(type: "int", nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Ip = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Outcome = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoginEvents", x => x.Id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_Users_Challenge",
                table: "Users",
                column: "Challenge",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Users_LinkHash",
                table: "Users",
                column: "LinkHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SerializedUnits_CurrentBranchId_Status_ProductId",
                table: "SerializedUnits",
                columns: new[] { "CurrentBranchId", "Status", "ProductId" });

            migrationBuilder.CreateIndex(
                name: "IX_SerializedUnits_InTransitTo",
                table: "SerializedUnits",
                column: "InTransitTo");

            migrationBuilder.CreateIndex(
                name: "IX_SerializedUnits_OrderItemId",
                table: "SerializedUnits",
                column: "OrderItemId");

            migrationBuilder.CreateIndex(
                name: "IX_Products_Name",
                table: "Products",
                column: "Name");

            migrationBuilder.AddForeignKey(
                name: "FK_SerializedUnits_Branches_InTransitTo",
                table: "SerializedUnits",
                column: "InTransitTo",
                principalTable: "Branches",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SerializedUnits_OrderItems_OrderItemId",
                table: "SerializedUnits",
                column: "OrderItemId",
                principalTable: "OrderItems",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql("""
                UPDATE SerializedUnits u JOIN SerialNumbers s ON s.SerializedUnitId = u.Id
                SET u.OrderItemId = s.OrderItemId, u.ScannedDate = s.ScannedDate;
                """);
            migrationBuilder.RenameTable(name: "SerialNumbers", newName: "ArchivedOrderSerials");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameTable(name: "ArchivedOrderSerials", newName: "SerialNumbers");
            migrationBuilder.Sql("""
                INSERT INTO SerialNumbers (OrderItemId, SerializedUnitId, Serial, Status, ScannedDate)
                SELECT u.OrderItemId, u.Id, u.SerialNumber, 'Received', u.ScannedDate
                FROM SerializedUnits u WHERE u.OrderItemId IS NOT NULL AND NOT EXISTS
                (SELECT 1 FROM SerialNumbers s WHERE s.SerializedUnitId = u.Id);
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_SerializedUnits_Branches_InTransitTo",
                table: "SerializedUnits");

            migrationBuilder.DropForeignKey(
                name: "FK_SerializedUnits_OrderItems_OrderItemId",
                table: "SerializedUnits");

            migrationBuilder.DropTable(
                name: "LoginEvents");

            migrationBuilder.DropIndex(
                name: "IX_Users_Challenge",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Users_LinkHash",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_SerializedUnits_CurrentBranchId_Status_ProductId",
                table: "SerializedUnits");

            migrationBuilder.DropIndex(
                name: "IX_SerializedUnits_InTransitTo",
                table: "SerializedUnits");

            migrationBuilder.DropIndex(
                name: "IX_SerializedUnits_OrderItemId",
                table: "SerializedUnits");

            migrationBuilder.DropIndex(
                name: "IX_Products_Name",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "Attempts",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "Challenge",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "CodeExpiry",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "Confirmed",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "Failures",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "LastStep",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "LinkExpiry",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "LinkHash",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "LockedUntil",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ProtectedCode",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ProtectedTotp",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "Revision",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "SessionVersion",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "InTransitTo",
                table: "SerializedUnits");

            migrationBuilder.DropColumn(
                name: "OrderItemId",
                table: "SerializedUnits");

            migrationBuilder.DropColumn(
                name: "Revision",
                table: "SerializedUnits");

            migrationBuilder.DropColumn(
                name: "ScannedDate",
                table: "SerializedUnits");

        }
    }
}
