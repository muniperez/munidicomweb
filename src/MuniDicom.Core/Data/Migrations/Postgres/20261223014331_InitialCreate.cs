using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MuniDicom.Core.Data.Migrations.Postgres
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ChangeFeed",
                columns: table => new
                {
                    Sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Action = table.Column<int>(type: "integer", nullable: false),
                    PartitionKey = table.Column<int>(type: "integer", nullable: false),
                    PartitionName = table.Column<string>(type: "text", nullable: false),
                    StudyInstanceUid = table.Column<string>(type: "text", nullable: false),
                    SeriesInstanceUid = table.Column<string>(type: "text", nullable: false),
                    SopInstanceUid = table.Column<string>(type: "text", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChangeFeed", x => x.Sequence);
                });

            migrationBuilder.CreateTable(
                name: "ExtendedQueryTags",
                columns: table => new
                {
                    Key = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Path = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    VR = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    PrivateCreator = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    QueryStatus = table.Column<int>(type: "integer", nullable: false),
                    ErrorCount = table.Column<int>(type: "integer", nullable: false),
                    OperationId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedTime = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExtendedQueryTags", x => x.Key);
                });

            migrationBuilder.CreateTable(
                name: "Operations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    PercentComplete = table.Column<int>(type: "integer", nullable: false),
                    CreatedTime = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastUpdatedTime = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    InputJson = table.Column<string>(type: "text", nullable: true),
                    ResultsJson = table.Column<string>(type: "text", nullable: true),
                    ResourcesJson = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Operations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Partitions",
                columns: table => new
                {
                    Key = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Partitions", x => x.Key);
                });

            migrationBuilder.CreateTable(
                name: "Studies",
                columns: table => new
                {
                    Key = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PartitionKey = table.Column<int>(type: "integer", nullable: false),
                    StudyInstanceUid = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PatientId = table.Column<string>(type: "text", nullable: true),
                    PatientName = table.Column<string>(type: "text", nullable: true),
                    PatientNameWords = table.Column<string>(type: "text", nullable: true),
                    PatientBirthDate = table.Column<string>(type: "text", nullable: true),
                    ReferringPhysicianName = table.Column<string>(type: "text", nullable: true),
                    ReferringPhysicianNameWords = table.Column<string>(type: "text", nullable: true),
                    StudyDate = table.Column<string>(type: "text", nullable: true),
                    StudyDescription = table.Column<string>(type: "text", nullable: true),
                    AccessionNumber = table.Column<string>(type: "text", nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastUpdated = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Studies", x => x.Key);
                });

            migrationBuilder.CreateTable(
                name: "Workitems",
                columns: table => new
                {
                    Key = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PartitionKey = table.Column<int>(type: "integer", nullable: false),
                    WorkitemUid = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ProcedureStepState = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    TransactionUid = table.Column<string>(type: "text", nullable: true),
                    PatientName = table.Column<string>(type: "text", nullable: true),
                    PatientNameWords = table.Column<string>(type: "text", nullable: true),
                    PatientId = table.Column<string>(type: "text", nullable: true),
                    StudyInstanceUid = table.Column<string>(type: "text", nullable: true),
                    ScheduledProcedureStepStartDateTime = table.Column<string>(type: "text", nullable: true),
                    AccessionNumber = table.Column<string>(type: "text", nullable: true),
                    RequestedProcedureId = table.Column<string>(type: "text", nullable: true),
                    ScheduledStationNameCode = table.Column<string>(type: "text", nullable: true),
                    ScheduledStationClassCode = table.Column<string>(type: "text", nullable: true),
                    ScheduledStationGeographicLocationCode = table.Column<string>(type: "text", nullable: true),
                    DatasetJson = table.Column<string>(type: "text", nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastUpdated = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workitems", x => x.Key);
                });

            migrationBuilder.CreateTable(
                name: "ExtendedQueryTagErrors",
                columns: table => new
                {
                    Key = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TagKey = table.Column<int>(type: "integer", nullable: false),
                    PartitionKey = table.Column<int>(type: "integer", nullable: false),
                    StudyInstanceUid = table.Column<string>(type: "text", nullable: false),
                    SeriesInstanceUid = table.Column<string>(type: "text", nullable: false),
                    SopInstanceUid = table.Column<string>(type: "text", nullable: false),
                    CreatedTime = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ErrorMessage = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExtendedQueryTagErrors", x => x.Key);
                    table.ForeignKey(
                        name: "FK_ExtendedQueryTagErrors_ExtendedQueryTags_TagKey",
                        column: x => x.TagKey,
                        principalTable: "ExtendedQueryTags",
                        principalColumn: "Key",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ExtendedQueryTagValues",
                columns: table => new
                {
                    Key = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TagKey = table.Column<int>(type: "integer", nullable: false),
                    PartitionKey = table.Column<int>(type: "integer", nullable: false),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    StudyKey = table.Column<long>(type: "bigint", nullable: false),
                    SeriesKey = table.Column<long>(type: "bigint", nullable: true),
                    InstanceKey = table.Column<long>(type: "bigint", nullable: true),
                    TextValue = table.Column<string>(type: "text", nullable: true),
                    Words = table.Column<string>(type: "text", nullable: true),
                    NumberValue = table.Column<double>(type: "double precision", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExtendedQueryTagValues", x => x.Key);
                    table.ForeignKey(
                        name: "FK_ExtendedQueryTagValues_ExtendedQueryTags_TagKey",
                        column: x => x.TagKey,
                        principalTable: "ExtendedQueryTags",
                        principalColumn: "Key",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Series",
                columns: table => new
                {
                    Key = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    StudyKey = table.Column<long>(type: "bigint", nullable: false),
                    PartitionKey = table.Column<int>(type: "integer", nullable: false),
                    SeriesInstanceUid = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Modality = table.Column<string>(type: "text", nullable: true),
                    PerformedProcedureStepStartDate = table.Column<string>(type: "text", nullable: true),
                    ManufacturerModelName = table.Column<string>(type: "text", nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastUpdated = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Series", x => x.Key);
                    table.ForeignKey(
                        name: "FK_Series_Studies_StudyKey",
                        column: x => x.StudyKey,
                        principalTable: "Studies",
                        principalColumn: "Key",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Instances",
                columns: table => new
                {
                    Key = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    StudyKey = table.Column<long>(type: "bigint", nullable: false),
                    SeriesKey = table.Column<long>(type: "bigint", nullable: false),
                    PartitionKey = table.Column<int>(type: "integer", nullable: false),
                    StudyInstanceUid = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SeriesInstanceUid = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SopInstanceUid = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SopClassUid = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    InstanceNumber = table.Column<int>(type: "integer", nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    OriginalVersion = table.Column<long>(type: "bigint", nullable: true),
                    TransferSyntaxUid = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    NumberOfFrames = table.Column<int>(type: "integer", nullable: false),
                    HasPixelData = table.Column<bool>(type: "boolean", nullable: false),
                    ContentLength = table.Column<long>(type: "bigint", nullable: false),
                    MetadataJson = table.Column<string>(type: "text", nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastUpdated = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Instances", x => x.Key);
                    table.ForeignKey(
                        name: "FK_Instances_Series_SeriesKey",
                        column: x => x.SeriesKey,
                        principalTable: "Series",
                        principalColumn: "Key",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Instances_Studies_StudyKey",
                        column: x => x.StudyKey,
                        principalTable: "Studies",
                        principalColumn: "Key");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChangeFeed_PartitionKey_StudyInstanceUid_SeriesInstanceUid_~",
                table: "ChangeFeed",
                columns: new[] { "PartitionKey", "StudyInstanceUid", "SeriesInstanceUid", "SopInstanceUid" });

            migrationBuilder.CreateIndex(
                name: "IX_ChangeFeed_Timestamp",
                table: "ChangeFeed",
                column: "Timestamp");

            migrationBuilder.CreateIndex(
                name: "IX_ExtendedQueryTagErrors_TagKey",
                table: "ExtendedQueryTagErrors",
                column: "TagKey");

            migrationBuilder.CreateIndex(
                name: "IX_ExtendedQueryTags_Path",
                table: "ExtendedQueryTags",
                column: "Path",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExtendedQueryTagValues_InstanceKey",
                table: "ExtendedQueryTagValues",
                column: "InstanceKey");

            migrationBuilder.CreateIndex(
                name: "IX_ExtendedQueryTagValues_SeriesKey",
                table: "ExtendedQueryTagValues",
                column: "SeriesKey");

            migrationBuilder.CreateIndex(
                name: "IX_ExtendedQueryTagValues_StudyKey",
                table: "ExtendedQueryTagValues",
                column: "StudyKey");

            migrationBuilder.CreateIndex(
                name: "IX_ExtendedQueryTagValues_TagKey_NumberValue",
                table: "ExtendedQueryTagValues",
                columns: new[] { "TagKey", "NumberValue" });

            migrationBuilder.CreateIndex(
                name: "IX_ExtendedQueryTagValues_TagKey_TextValue",
                table: "ExtendedQueryTagValues",
                columns: new[] { "TagKey", "TextValue" });

            migrationBuilder.CreateIndex(
                name: "IX_Instances_PartitionKey_SopInstanceUid",
                table: "Instances",
                columns: new[] { "PartitionKey", "SopInstanceUid" });

            migrationBuilder.CreateIndex(
                name: "IX_Instances_PartitionKey_StudyInstanceUid_SeriesInstanceUid_S~",
                table: "Instances",
                columns: new[] { "PartitionKey", "StudyInstanceUid", "SeriesInstanceUid", "SopInstanceUid" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Instances_SeriesKey",
                table: "Instances",
                column: "SeriesKey");

            migrationBuilder.CreateIndex(
                name: "IX_Instances_StudyKey",
                table: "Instances",
                column: "StudyKey");

            migrationBuilder.CreateIndex(
                name: "IX_Operations_Status",
                table: "Operations",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_Partitions_Name",
                table: "Partitions",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Series_PartitionKey_Modality",
                table: "Series",
                columns: new[] { "PartitionKey", "Modality" });

            migrationBuilder.CreateIndex(
                name: "IX_Series_PartitionKey_SeriesInstanceUid",
                table: "Series",
                columns: new[] { "PartitionKey", "SeriesInstanceUid" });

            migrationBuilder.CreateIndex(
                name: "IX_Series_StudyKey_SeriesInstanceUid",
                table: "Series",
                columns: new[] { "StudyKey", "SeriesInstanceUid" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Studies_PartitionKey_AccessionNumber",
                table: "Studies",
                columns: new[] { "PartitionKey", "AccessionNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_Studies_PartitionKey_PatientId",
                table: "Studies",
                columns: new[] { "PartitionKey", "PatientId" });

            migrationBuilder.CreateIndex(
                name: "IX_Studies_PartitionKey_PatientName",
                table: "Studies",
                columns: new[] { "PartitionKey", "PatientName" });

            migrationBuilder.CreateIndex(
                name: "IX_Studies_PartitionKey_StudyDate",
                table: "Studies",
                columns: new[] { "PartitionKey", "StudyDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Studies_PartitionKey_StudyInstanceUid",
                table: "Studies",
                columns: new[] { "PartitionKey", "StudyInstanceUid" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Workitems_PartitionKey_ProcedureStepState",
                table: "Workitems",
                columns: new[] { "PartitionKey", "ProcedureStepState" });

            migrationBuilder.CreateIndex(
                name: "IX_Workitems_PartitionKey_WorkitemUid",
                table: "Workitems",
                columns: new[] { "PartitionKey", "WorkitemUid" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChangeFeed");

            migrationBuilder.DropTable(
                name: "ExtendedQueryTagErrors");

            migrationBuilder.DropTable(
                name: "ExtendedQueryTagValues");

            migrationBuilder.DropTable(
                name: "Instances");

            migrationBuilder.DropTable(
                name: "Operations");

            migrationBuilder.DropTable(
                name: "Partitions");

            migrationBuilder.DropTable(
                name: "Workitems");

            migrationBuilder.DropTable(
                name: "ExtendedQueryTags");

            migrationBuilder.DropTable(
                name: "Series");

            migrationBuilder.DropTable(
                name: "Studies");
        }
    }
}
