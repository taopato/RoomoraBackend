using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMealCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AppAdmins",
                columns: table => new
                {
                    UserId = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "sysutcdatetime()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppAdmins", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_AppAdmins_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MealIngredients",
                columns: table => new
                {
                    Id = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Aisle = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Unit = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    GramsPerUnit = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false),
                    Packs = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Loose = table.Column<bool>(type: "bit", nullable: false),
                    Price = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false),
                    Protein = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false),
                    Kcal = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false),
                    ShelfDays = table.Column<int>(type: "int", nullable: false),
                    Allergens = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Staple = table.Column<bool>(type: "bit", nullable: false),
                    Free = table.Column<bool>(type: "bit", nullable: false),
                    Season = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    MeasureStyle = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    MeasureCup = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false),
                    MeasureTbsp = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false),
                    MeasureTsp = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false),
                    MeasurePiece = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false),
                    MeasureLabel = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    MeasureNote = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    MeasureWhole = table.Column<bool>(type: "bit", nullable: false),
                    SearchQuery = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    SearchCategories = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    SearchMust = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    SearchNot = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MealIngredients", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MealRecipes",
                columns: table => new
                {
                    Id = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Type = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Cuisine = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Difficulty = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Minutes = table.Column<int>(type: "int", nullable: false),
                    WaitHours = table.Column<decimal>(type: "decimal(5,1)", precision: 5, scale: 1, nullable: false),
                    Meals = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Styles = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Equip = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Sides = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Keeps = table.Column<bool>(type: "bit", nullable: false),
                    Soak = table.Column<bool>(type: "bit", nullable: false),
                    Img = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MealRecipes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MealRecipeItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RecipeId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    IngredientId = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Grams = table.Column<decimal>(type: "decimal(8,2)", precision: 8, scale: 2, nullable: false),
                    Optional = table.Column<bool>(type: "bit", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MealRecipeItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MealRecipeItems_MealIngredients_IngredientId",
                        column: x => x.IngredientId,
                        principalTable: "MealIngredients",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_MealRecipeItems_MealRecipes_RecipeId",
                        column: x => x.RecipeId,
                        principalTable: "MealRecipes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MealRecipeMethods",
                columns: table => new
                {
                    RecipeId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Method = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Minutes = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MealRecipeMethods", x => new { x.RecipeId, x.Method });
                    table.ForeignKey(
                        name: "FK_MealRecipeMethods_MealRecipes_RecipeId",
                        column: x => x.RecipeId,
                        principalTable: "MealRecipes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MealRecipeSteps",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RecipeId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Method = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MealRecipeSteps", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MealRecipeSteps_MealRecipes_RecipeId",
                        column: x => x.RecipeId,
                        principalTable: "MealRecipes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MealRecipeItems_IngredientId",
                table: "MealRecipeItems",
                column: "IngredientId");

            migrationBuilder.CreateIndex(
                name: "IX_MealRecipeItems_RecipeId_SortOrder",
                table: "MealRecipeItems",
                columns: new[] { "RecipeId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_MealRecipeSteps_RecipeId_Method_SortOrder",
                table: "MealRecipeSteps",
                columns: new[] { "RecipeId", "Method", "SortOrder" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AppAdmins");

            migrationBuilder.DropTable(
                name: "MealRecipeItems");

            migrationBuilder.DropTable(
                name: "MealRecipeMethods");

            migrationBuilder.DropTable(
                name: "MealRecipeSteps");

            migrationBuilder.DropTable(
                name: "MealIngredients");

            migrationBuilder.DropTable(
                name: "MealRecipes");
        }
    }
}
