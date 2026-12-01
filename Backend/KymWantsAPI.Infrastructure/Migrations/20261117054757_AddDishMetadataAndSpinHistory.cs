using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KymWantsAPI.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddDishMetadataAndSpinHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "prep_minutes",
                table: "dishes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<short>(
                name: "price_tier",
                table: "dishes",
                type: "smallint",
                nullable: true);

            migrationBuilder.AddColumn<List<string>>(
                name: "tags",
                table: "dishes",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'::text[]");

            migrationBuilder.CreateTable(
                name: "spin_histories",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    dish_id = table.Column<Guid>(type: "uuid", nullable: true),
                    collection_id = table.Column<Guid>(type: "uuid", nullable: true),
                    dish_name = table.Column<string>(type: "character varying", maxLength: 150, nullable: false),
                    category_name = table.Column<string>(type: "character varying", maxLength: 100, nullable: true),
                    accepted_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_spin_histories", x => x.id);
                    table.ForeignKey(
                        name: "FK_spin_histories_dishes_dish_id",
                        column: x => x.dish_id,
                        principalTable: "dishes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_spin_histories_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_spin_histories_dish_id",
                table: "spin_histories",
                column: "dish_id");

            migrationBuilder.CreateIndex(
                name: "IX_spin_histories_user_id_accepted_at_utc",
                table: "spin_histories",
                columns: new[] { "user_id", "accepted_at_utc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "spin_histories");

            migrationBuilder.DropColumn(
                name: "prep_minutes",
                table: "dishes");

            migrationBuilder.DropColumn(
                name: "price_tier",
                table: "dishes");

            migrationBuilder.DropColumn(
                name: "tags",
                table: "dishes");
        }
    }
}
