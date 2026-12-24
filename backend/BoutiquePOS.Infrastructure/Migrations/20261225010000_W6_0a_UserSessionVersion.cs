using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <summary>
    /// W6-0a (GAP-W6-002, cross-track F-48): a session version per user. The database raises it whenever
    /// "IsActive", "Role" or "PasswordHash" changes, whoever makes the change (application or a database script), so
    /// the server can refuse every token issued before the change. Existing users start at 0; tokens issued before this
    /// migration carry no version and count as 0, so they keep working until the user is next switched off, given
    /// another role or a new password.
    /// </summary>
    public partial class W6_0a_UserSessionVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SessionVersion",
                table: "Users",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.Sql(@"
CREATE OR REPLACE FUNCTION users_session_version() RETURNS trigger AS $$
BEGIN
    IF NEW.""IsActive"" IS DISTINCT FROM OLD.""IsActive""
       OR NEW.""Role"" IS DISTINCT FROM OLD.""Role""
       OR NEW.""PasswordHash"" IS DISTINCT FROM OLD.""PasswordHash"" THEN
        NEW.""SessionVersion"" := OLD.""SessionVersion"" + 1;
    END IF;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

CREATE TRIGGER trg_users_session_version
    BEFORE UPDATE ON ""Users""
    FOR EACH ROW EXECUTE FUNCTION users_session_version();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DROP TRIGGER IF EXISTS trg_users_session_version ON ""Users"";
DROP FUNCTION IF EXISTS users_session_version();");

            migrationBuilder.DropColumn(
                name: "SessionVersion",
                table: "Users");
        }
    }
}
