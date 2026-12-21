using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccessLayer.Migrations
{
    /// <inheritdoc />
    public partial class HashRefreshTokens : Migration
    {
        
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_TbRefreshTokens_Token", table: "TbRefreshTokens");

            // 1. add the new column (nullable for now, so existing rows are allowed)
            migrationBuilder.AddColumn<string>(
                name: "TokenHash", table: "TbRefreshTokens",
                type: "nvarchar(64)", maxLength: 64, nullable: true);
         
            // 2. hash every existing plaintext token inside the database, so live sessions keep working.
            //    SHA2_256 over the ASCII text, written as hex: the same result as RefreshTokenHasher.Hash
            migrationBuilder.Sql(
                "UPDATE TbRefreshTokens SET TokenHash = CONVERT(varchar(64), HASHBYTES('SHA2_256', CAST(Token AS varchar(256))), 2)");

            // 3. now every row has a value, so the column can be required
            migrationBuilder.AlterColumn<string>(
                name: "TokenHash", table: "TbRefreshTokens",
                type: "nvarchar(64)", maxLength: 64, nullable: false,
                oldClrType: typeof(string), oldType: "nvarchar(64)", oldMaxLength: 64, oldNullable: true);

            // 4. the plaintext tokens disappear from the database
            migrationBuilder.DropColumn(name: "Token", table: "TbRefreshTokens");

            migrationBuilder.CreateIndex(
                name: "IX_TbRefreshTokens_TokenHash", table: "TbRefreshTokens",
                column: "TokenHash", unique: true);
        }

        /// <inheritdoc />
        /// 
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // A hash cannot be turned back into the token. Going back means every session ends.
            migrationBuilder.Sql("DELETE FROM TbRefreshTokens");

            migrationBuilder.DropIndex(name: "IX_TbRefreshTokens_TokenHash", table: "TbRefreshTokens");
            migrationBuilder.DropColumn(name: "TokenHash", table: "TbRefreshTokens");

            migrationBuilder.AddColumn<string>(
                name: "Token", table: "TbRefreshTokens",
                type: "nvarchar(256)", maxLength: 256, nullable: false, defaultValue: "");

            migrationBuilder.CreateIndex(
                name: "IX_TbRefreshTokens_Token", table: "TbRefreshTokens",
                column: "Token", unique: true);
        }
    
    }
}
