using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PROJEKTAS.Migrations
{
    /// <inheritdoc />
    public partial class HashStoredRefreshTokens : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE dbo.RefreshTokens
                SET Token = 'sha256:' + CONVERT(varchar(64),
                    HASHBYTES('SHA2_256', CONVERT(nvarchar(max), Token)), 2)
                WHERE Token NOT LIKE 'sha256:%';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Pradinių žetonų iš maišos atkurti negalima");
        }
    }
}
