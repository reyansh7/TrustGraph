using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrustGraph.Infrastructure.Migrations
{
    /// <summary>
    /// The reference schema of Phase 0, run unchanged (ADR 0035). The designer file records the tables the
    /// model maps. contracts/sql/001_core.sql is frozen from here on: change the schema with a new migration.
    /// </summary>
    public partial class Reference : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(ReferenceSql());

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            throw new System.NotSupportedException("The reference schema is not reverted: restore a backup instead.");

        internal static string ReferenceSql()
        {
            using var stream = typeof(Reference).Assembly.GetManifestResourceStream("001_core.sql");
            using var reader = new System.IO.StreamReader(stream);
            return reader.ReadToEnd();
        }
    }
}
