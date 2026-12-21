using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccessLayer.Migrations
{
    /// <inheritdoc />
    public partial class SyncRefreshTokenSnapshot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Intentionally empty. HashRefreshTokens already dropped the Token column;
            // this migration only brings the model snapshot in line with the entity.
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Intentionally empty. HashRefreshTokens already dropped the Token column;
            // this migration only brings the model snapshot in line with the entity.
        }
    }
}
