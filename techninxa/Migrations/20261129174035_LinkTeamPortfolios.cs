using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace techninxa.Migrations
{
    /// <inheritdoc />
    public partial class LinkTeamPortfolios : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PortfolioUrl",
                table: "TeamMembers",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            // Match the identities confirmed by the existing portfolio pages. IDs differ between databases.
            migrationBuilder.Sql("""
                UPDATE team
                SET [PortfolioUrl] = portfolio.[Url]
                FROM [TeamMembers] AS team
                INNER JOIN (VALUES
                    (N'sk ashik e ahmed', N'/ashik'),
                    (N'sk ashik-e-ahmed', N'/ashik'),
                    (N'sk ashik', N'/ashik'),
                    (N'mehedi hasan', N'/mehadi'),
                    (N'mehadi hasan', N'/mehadi'),
                    (N'sumaiya amrin', N'/amrin'),
                    (N'sheikh jobayer alam', N'/labib'),
                    (N'mh anik', N'/anik'),
                    (N'billal design studio', N'/billal'),
                    (N'murad hossain', N'/murad'),
                    (N'nazmul haque', N'/nazmul')
                ) AS portfolio([MemberName], [Url])
                    ON LOWER(LTRIM(RTRIM(team.[Name]))) = portfolio.[MemberName]
                WHERE team.[PortfolioUrl] IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PortfolioUrl",
                table: "TeamMembers");
        }
    }
}
