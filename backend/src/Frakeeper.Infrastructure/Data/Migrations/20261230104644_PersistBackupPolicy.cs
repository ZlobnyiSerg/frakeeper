using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Frakeeper.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class PersistBackupPolicy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "BackupRequired",
                table: "Batches",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            // Older incomplete Move batches do not record the original backup policy. Fail closed on replay.
            migrationBuilder.Sql("UPDATE Batches SET BackupRequired = 1 WHERE Mode = 2 AND State <> 2");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BackupRequired",
                table: "Batches");
        }
    }
}
