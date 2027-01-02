using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Frakeeper.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class ObjectStorageAndAlbumSharing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ObjectStoreId",
                table: "Locations",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ObjectStoreId",
                table: "Batches",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ShareId",
                table: "Albums",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SharePasswordHash",
                table: "Albums",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ShareVideos",
                table: "Albums",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_Albums_ShareId",
                table: "Albums",
                column: "ShareId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Albums_ShareId",
                table: "Albums");

            migrationBuilder.DropColumn(
                name: "ObjectStoreId",
                table: "Locations");

            migrationBuilder.DropColumn(
                name: "ObjectStoreId",
                table: "Batches");

            migrationBuilder.DropColumn(
                name: "ShareId",
                table: "Albums");

            migrationBuilder.DropColumn(
                name: "SharePasswordHash",
                table: "Albums");

            migrationBuilder.DropColumn(
                name: "ShareVideos",
                table: "Albums");
        }
    }
}
