using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddExpenseRecordedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "RecordedAt",
                table: "Expenses",
                type: "datetime2",
                nullable: true);

            // Eski kayıtlar için yaklaşık eklenme anı:
            // 1) Tekil harcamanın borç satırları kayıtla aynı anda yazılır; en erken satır zamanı kullanılır.
            migrationBuilder.Sql(@"
UPDATE e SET e.RecordedAt = l.FirstLineAt
FROM Expenses e
CROSS APPLY (SELECT MIN(x.CreatedAt) AS FirstLineAt FROM LedgerLines x WHERE x.ExpenseId = e.Id) l
WHERE e.RecordedAt IS NULL AND e.ParentExpenseId IS NULL AND l.FirstLineAt IS NOT NULL;");

            // 2) Kalanlar (plan üst/alt kayıtları, borç satırı olmayanlar): Id sırası ekleme sırasıdır;
            //    kendinden önceki en geç bilinen an alt sınırdır. Hiç yoksa seçilen tarih kullanılır.
            migrationBuilder.Sql(@"
UPDATE e SET e.RecordedAt = COALESCE(p.PreviousAt, e.CreatedDate)
FROM Expenses e
OUTER APPLY (SELECT MAX(x.RecordedAt) AS PreviousAt FROM Expenses x WHERE x.Id < e.Id AND x.RecordedAt IS NOT NULL) p
WHERE e.RecordedAt IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RecordedAt",
                table: "Expenses");
        }
    }
}
