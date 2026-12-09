using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Prosirius.Noc.Migrations.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class UtelogyConnector : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Alarms_MonitoringRecordId",
                table: "Alarms");

            migrationBuilder.AddColumn<string>(
                name: "AttributesJson",
                table: "MonitoringRecords",
                type: "character varying(8000)",
                maxLength: 8000,
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AddColumn<string>(
                name: "ParentSourceObjectId",
                table: "MonitoringRecords",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "RetiredUtc",
                table: "MonitoringRecords",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceObjectKind",
                table: "MonitoringRecords",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "device");

            migrationBuilder.AddColumn<bool>(
                name: "AcknowledgedAtSource",
                table: "Alarms",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "AcknowledgedBy",
                table: "Alarms",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "AcknowledgedUtc",
                table: "Alarms",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClearedReason",
                table: "Alarms",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DiscoveryRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uuid", nullable: false),
                    IntegrationInstanceId = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerIntegrationMappingId = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceTenantId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    StartedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    StartedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    AppliedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    AppliedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ErrorSummary = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DiscoveryRuns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DiscoveryRuns_CustomerIntegrationMappings_CustomerIntegrati~",
                        column: x => x.CustomerIntegrationMappingId,
                        principalTable: "CustomerIntegrationMappings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_DiscoveryRuns_IntegrationInstances_IntegrationInstanceId",
                        column: x => x.IntegrationInstanceId,
                        principalTable: "IntegrationInstances",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StateChanges",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uuid", nullable: false),
                    MonitoringRecordId = table.Column<Guid>(type: "uuid", nullable: false),
                    FromState = table.Column<int>(type: "integer", nullable: false),
                    ToState = table.Column<int>(type: "integer", nullable: false),
                    SourceStateText = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ChangedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StateChanges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StateChanges_MonitoringRecords_MonitoringRecordId",
                        column: x => x.MonitoringRecordId,
                        principalTable: "MonitoringRecords",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DiscoveryChanges",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uuid", nullable: false),
                    DiscoveryRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    SourceObjectId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    SourceObjectKind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ParentSourceObjectId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    DisplayName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    PreviousDisplayName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ProposedAttributesJson = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false),
                    PreviousAttributesJson = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                    MonitoringRecordId = table.Column<Guid>(type: "uuid", nullable: true),
                    Decision = table.Column<int>(type: "integer", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DiscoveryChanges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DiscoveryChanges_DiscoveryRuns_DiscoveryRunId",
                        column: x => x.DiscoveryRunId,
                        principalTable: "DiscoveryRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Alarms_MonitoringRecordId_State",
                table: "Alarms",
                columns: new[] { "MonitoringRecordId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_DiscoveryChanges_DiscoveryRunId",
                table: "DiscoveryChanges",
                column: "DiscoveryRunId");

            migrationBuilder.CreateIndex(
                name: "IX_DiscoveryRuns_CustomerIntegrationMappingId_Status",
                table: "DiscoveryRuns",
                columns: new[] { "CustomerIntegrationMappingId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_DiscoveryRuns_IntegrationInstanceId",
                table: "DiscoveryRuns",
                column: "IntegrationInstanceId");

            migrationBuilder.CreateIndex(
                name: "IX_StateChanges_ChangedUtc",
                table: "StateChanges",
                column: "ChangedUtc");

            migrationBuilder.CreateIndex(
                name: "IX_StateChanges_MonitoringRecordId_ChangedUtc",
                table: "StateChanges",
                columns: new[] { "MonitoringRecordId", "ChangedUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DiscoveryChanges");

            migrationBuilder.DropTable(
                name: "StateChanges");

            migrationBuilder.DropTable(
                name: "DiscoveryRuns");

            migrationBuilder.DropIndex(
                name: "IX_Alarms_MonitoringRecordId_State",
                table: "Alarms");

            migrationBuilder.DropColumn(
                name: "AttributesJson",
                table: "MonitoringRecords");

            migrationBuilder.DropColumn(
                name: "ParentSourceObjectId",
                table: "MonitoringRecords");

            migrationBuilder.DropColumn(
                name: "RetiredUtc",
                table: "MonitoringRecords");

            migrationBuilder.DropColumn(
                name: "SourceObjectKind",
                table: "MonitoringRecords");

            migrationBuilder.DropColumn(
                name: "AcknowledgedAtSource",
                table: "Alarms");

            migrationBuilder.DropColumn(
                name: "AcknowledgedBy",
                table: "Alarms");

            migrationBuilder.DropColumn(
                name: "AcknowledgedUtc",
                table: "Alarms");

            migrationBuilder.DropColumn(
                name: "ClearedReason",
                table: "Alarms");

            migrationBuilder.CreateIndex(
                name: "IX_Alarms_MonitoringRecordId",
                table: "Alarms",
                column: "MonitoringRecordId");
        }
    }
}
