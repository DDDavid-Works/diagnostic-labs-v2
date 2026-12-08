using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DiagnosticLabs.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ChestXray : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ChestXrayReports",
                columns: table => new
                {
                    LabReportId = table.Column<long>(type: "bigint", nullable: false),
                    FileNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Examination = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Findings = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Impression = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChestXrayReports", x => x.LabReportId);
                    table.ForeignKey(
                        name: "FK_ChestXrayReports_LabReports_LabReportId",
                        column: x => x.LabReportId,
                        principalTable: "LabReports",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.Sql(ChestXraySql);
        }

        /// <summary>
        /// The Chest X-ray module (36) after Physical Examination (Walk-In) in the results menu, linked to the client's existing "Chest X-ray" service (made at
        /// price 0 when there is none); its lists (the examination, a normal-chest findings text, the impression, and the shared Radiologist list with the
        /// radiologist of the client's sheet) and its saved defaults, so a normal chest needs no typing. Each step runs once only, and nothing is added to a
        /// database without the lab modules (a fresh one stays empty for the legacy script).
        /// The legacy migration script runs this same SQL (tools/Generate-LegacyMigration.ps1 reads it from here).
        /// </summary>
        internal const string ChestXraySql = """
            IF EXISTS (SELECT 1 FROM Modules WHERE Id = 6) AND NOT EXISTS (SELECT 1 FROM Modules WHERE Id = 36)
            BEGIN
                DECLARE @serviceIdCx bigint = (SELECT TOP 1 s.Id FROM Services s WHERE s.ServiceName = N'Chest X-ray' AND NOT EXISTS (SELECT 1 FROM Modules m WHERE m.ServiceId = s.Id) ORDER BY s.IsActive DESC, s.Id);
                IF @serviceIdCx IS NULL
                BEGIN
                    INSERT INTO Services (ServiceName, ServiceDescription, Price, CreatedAtUtc, UpdatedAtUtc, IsActive) VALUES (N'Chest X-ray', N'Chest X-ray', 0, SYSUTCDATETIME(), SYSUTCDATETIME(), 1);
                    SET @serviceIdCx = SCOPE_IDENTITY();
                END
                INSERT INTO Modules (Id, ModuleTypeId, ModuleName, HasView, HasCreate, HasEdit, HasDelete, HasSearch, HasPrint, HasShowList, HasSetDefaults, Icon, SortOrder, IsActive, ServiceId)
                SELECT 36, ModuleTypeId, N'Chest X-ray', HasView, HasCreate, HasEdit, HasDelete, HasSearch, HasPrint, HasShowList, HasSetDefaults, Icon, 17, 1, @serviceIdCx FROM Modules WHERE Id = 6;
            END
            IF EXISTS (SELECT 1 FROM Modules WHERE Id = 36)
            BEGIN
                DECLARE @normalCx nvarchar(400) = CONCAT(N'Lung fields are clear.', CHAR(13), CHAR(10), N'Heart and great vessels are within normal size and configuration.', CHAR(13), CHAR(10), N'Other chest structures are unremarkable.');
                IF NOT EXISTS (SELECT 1 FROM LookupValues WHERE ModuleId IS NULL AND Kind = 2 AND FieldName = N'Radiologist')
                    INSERT INTO LookupValues (ModuleId, Kind, FieldName, Title, Value, LicenseNo, CreatedAtUtc, UpdatedAtUtc, IsActive)
                    VALUES (NULL, 2, N'Radiologist', NULL, N'FELICITO C. SARMIENTO, M.D., FPCR', NULL, SYSUTCDATETIME(), SYSUTCDATETIME(), 1);
                IF NOT EXISTS (SELECT 1 FROM LookupValues WHERE ModuleId = 36 AND FieldName = N'Examination')
                    INSERT INTO LookupValues (ModuleId, Kind, FieldName, Title, Value, LicenseNo, CreatedAtUtc, UpdatedAtUtc, IsActive)
                    VALUES (36, 2, N'Examination', NULL, N'Chest X-ray PA', NULL, SYSUTCDATETIME(), SYSUTCDATETIME(), 1);
                IF NOT EXISTS (SELECT 1 FROM LookupValues WHERE ModuleId = 36 AND FieldName = N'Impression')
                    INSERT INTO LookupValues (ModuleId, Kind, FieldName, Title, Value, LicenseNo, CreatedAtUtc, UpdatedAtUtc, IsActive)
                    VALUES (36, 2, N'Impression', NULL, N'NEGATIVE CHEST FINDINGS', NULL, SYSUTCDATETIME(), SYSUTCDATETIME(), 1);
                IF NOT EXISTS (SELECT 1 FROM LookupValues WHERE ModuleId = 36 AND FieldName = N'Findings')
                    INSERT INTO LookupValues (ModuleId, Kind, FieldName, Title, Value, LicenseNo, CreatedAtUtc, UpdatedAtUtc, IsActive)
                    VALUES (36, 3, N'Findings', N'Normal chest', @normalCx, NULL, SYSUTCDATETIME(), SYSUTCDATETIME(), 1);
                IF NOT EXISTS (SELECT 1 FROM ModuleDefaults WHERE ModuleId = 36)
                    INSERT INTO ModuleDefaults (ModuleId, Defaults, IsActive, CreatedAtUtc, UpdatedAtUtc) VALUES (36, N'{}', 1, SYSUTCDATETIME(), SYSUTCDATETIME());
                UPDATE ModuleDefaults SET Defaults = JSON_MODIFY(Defaults, '$."Examination"', N'Chest X-ray PA') WHERE ModuleId = 36 AND ISJSON(Defaults) = 1 AND JSON_VALUE(Defaults, '$."Examination"') IS NULL;
                UPDATE ModuleDefaults SET Defaults = JSON_MODIFY(Defaults, '$."Findings"', @normalCx) WHERE ModuleId = 36 AND ISJSON(Defaults) = 1 AND JSON_VALUE(Defaults, '$."Findings"') IS NULL;
                UPDATE ModuleDefaults SET Defaults = JSON_MODIFY(Defaults, '$."Impression"', N'NEGATIVE CHEST FINDINGS') WHERE ModuleId = 36 AND ISJSON(Defaults) = 1 AND JSON_VALUE(Defaults, '$."Impression"') IS NULL;
                UPDATE ModuleDefaults SET Defaults = JSON_MODIFY(Defaults, '$."Pathologist"', N'FELICITO C. SARMIENTO, M.D., FPCR') WHERE ModuleId = 36 AND ISJSON(Defaults) = 1 AND JSON_VALUE(Defaults, '$."Pathologist"') IS NULL;
            END
            """;

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The Radiologist list and the Chest X-ray service stay: the client may have added to the one and priced the other.
            migrationBuilder.Sql("""
                DELETE FROM UserPermissions WHERE ModuleId = 36;
                DELETE FROM ModuleDefaults WHERE ModuleId = 36;
                DELETE FROM LookupValues WHERE ModuleId = 36;
                DELETE FROM Modules WHERE Id = 36;
                """);

            migrationBuilder.DropTable(
                name: "ChestXrayReports");
        }
    }
}
