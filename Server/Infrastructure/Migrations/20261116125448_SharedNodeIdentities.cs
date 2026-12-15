using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gaeco.ExcelImporter.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SharedNodeIdentities : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_node_identities_UseCaseId_ClassificationIdentifier_SourceId",
                table: "node_identities");

            // A record imported into several use cases has one row per use case; one of them stays,
            // so that the new unique index can be created.
            migrationBuilder.Sql(
                """
                DELETE FROM node_identities AS duplicate
                USING node_identities AS kept
                WHERE duplicate."ClassificationIdentifier" = kept."ClassificationIdentifier"
                  AND duplicate."SourceId" = kept."SourceId"
                  AND duplicate."Id" > kept."Id";
                """);

            migrationBuilder.DropColumn(
                name: "UseCaseId",
                table: "node_identities");

            migrationBuilder.CreateIndex(
                name: "IX_node_identities_ClassificationIdentifier_SourceId",
                table: "node_identities",
                columns: new[] { "ClassificationIdentifier", "SourceId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_node_identities_ClassificationIdentifier_SourceId",
                table: "node_identities");

            migrationBuilder.AddColumn<Guid>(
                name: "UseCaseId",
                table: "node_identities",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.CreateIndex(
                name: "IX_node_identities_UseCaseId_ClassificationIdentifier_SourceId",
                table: "node_identities",
                columns: new[] { "UseCaseId", "ClassificationIdentifier", "SourceId" },
                unique: true);
        }
    }
}
