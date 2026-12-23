using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MuniDicom.Core.Data.Migrations.Sqlite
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
                    Sequence = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Timestamp = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Action = table.Column<int>(type: "INTEGER", nullable: false),
                    PartitionKey = table.Column<int>(type: "INTEGER", nullable: false),
                    PartitionName = table.Column<string>(type: "TEXT", nullable: false),
                    StudyInstanceUid = table.Column<string>(type: "TEXT", nullable: false),
                    SeriesInstanceUid = table.Column<string>(type: "TEXT", nullable: false),
                    SopInstanceUid = table.Column<string>(type: "TEXT", nullable: false),
                    Version = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChangeFeed", x => x.Sequence);
                });

            migrationBuilder.CreateTable(
                name: "ExtendedQueryTags",
                columns: table => new
                {
                    Key = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Path = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    VR = table.Column<string>(type: "TEXT", maxLength: 2, nullable: false),
                    PrivateCreator = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    Level = table.Column<int>(type: "INTEGER", nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    QueryStatus = table.Column<int>(type: "INTEGER", nullable: false),
                    ErrorCount = table.Column<int>(type: "INTEGER", nullable: false),
                    OperationId = table.Column<Guid>(type: "TEXT", nullable: true),
                    CreatedTime = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExtendedQueryTags", x => x.Key);
                });

            migrationBuilder.CreateTable(
                name: "Operations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Type = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    PercentComplete = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedTime = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastUpdatedTime = table.Column<DateTime>(type: "TEXT", nullable: false),
                    InputJson = table.Column<string>(type: "TEXT", nullable: true),
                    ResultsJson = table.Column<string>(type: "TEXT", nullable: true),
                    ResourcesJson = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Operations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Partitions",
                columns: table => new
                {
                    Key = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Partitions", x => x.Key);
                });

            migrationBuilder.CreateTable(
                name: "Studies",
                columns: table => new
                {
                    Key = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PartitionKey = table.Column<int>(type: "INTEGER", nullable: false),
                    StudyInstanceUid = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    PatientId = table.Column<string>(type: "TEXT", nullable: true),
                    PatientName = table.Column<string>(type: "TEXT", nullable: true),
                    PatientNameWords = table.Column<string>(type: "TEXT", nullable: true),
                    PatientBirthDate = table.Column<string>(type: "TEXT", nullable: true),
                    ReferringPhysicianName = table.Column<string>(type: "TEXT", nullable: true),
                    ReferringPhysicianNameWords = table.Column<string>(type: "TEXT", nullable: true),
                    StudyDate = table.Column<string>(type: "TEXT", nullable: true),
                    StudyDescription = table.Column<string>(type: "TEXT", nullable: true),
                    AccessionNumber = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastUpdated = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Studies", x => x.Key);
                });

            migrationBuilder.CreateTable(
                name: "Workitems",
                columns: table => new
                {
                    Key = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PartitionKey = table.Column<int>(type: "INTEGER", nullable: false),
                    WorkitemUid = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    ProcedureStepState = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    TransactionUid = table.Column<string>(type: "TEXT", nullable: true),
                    PatientName = table.Column<string>(type: "TEXT", nullable: true),
                    PatientNameWords = table.Column<string>(type: "TEXT", nullable: true),
                    PatientId = table.Column<string>(type: "TEXT", nullable: true),
                    StudyInstanceUid = table.Column<string>(type: "TEXT", nullable: true),
                    ScheduledProcedureStepStartDateTime = table.Column<string>(type: "TEXT", nullable: true),
                    AccessionNumber = table.Column<string>(type: "TEXT", nullable: true),
                    RequestedProcedureId = table.Column<string>(type: "TEXT", nullable: true),
                    ScheduledStationNameCode = table.Column<string>(type: "TEXT", nullable: true),
                    ScheduledStationClassCode = table.Column<string>(type: "TEXT", nullable: true),
                    ScheduledStationGeographicLocationCode = table.Column<string>(type: "TEXT", nullable: true),
                    DatasetJson = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastUpdated = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workitems", x => x.Key);
                });

            migrationBuilder.CreateTable(
                name: "ExtendedQueryTagErrors",
                columns: table => new
                {
                    Key = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TagKey = table.Column<int>(type: "INTEGER", nullable: false),
                    PartitionKey = table.Column<int>(type: "INTEGER", nullable: false),
                    StudyInstanceUid = table.Column<string>(type: "TEXT", nullable: false),
                    SeriesInstanceUid = table.Column<string>(type: "TEXT", nullable: false),
                    SopInstanceUid = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedTime = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ErrorMessage = table.Column<string>(type: "TEXT", nullable: false)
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
                    Key = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TagKey = table.Column<int>(type: "INTEGER", nullable: false),
                    PartitionKey = table.Column<int>(type: "INTEGER", nullable: false),
                    Level = table.Column<int>(type: "INTEGER", nullable: false),
                    StudyKey = table.Column<long>(type: "INTEGER", nullable: false),
                    SeriesKey = table.Column<long>(type: "INTEGER", nullable: true),
                    InstanceKey = table.Column<long>(type: "INTEGER", nullable: true),
                    TextValue = table.Column<string>(type: "TEXT", nullable: true),
                    Words = table.Column<string>(type: "TEXT", nullable: true),
                    NumberValue = table.Column<double>(type: "REAL", nullable: true)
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
                    Key = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    StudyKey = table.Column<long>(type: "INTEGER", nullable: false),
                    PartitionKey = table.Column<int>(type: "INTEGER", nullable: false),
                    SeriesInstanceUid = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Modality = table.Column<string>(type: "TEXT", nullable: true),
                    PerformedProcedureStepStartDate = table.Column<string>(type: "TEXT", nullable: true),
                    ManufacturerModelName = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastUpdated = table.Column<DateTime>(type: "TEXT", nullable: false)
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
                    Key = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    StudyKey = table.Column<long>(type: "INTEGER", nullable: false),
                    SeriesKey = table.Column<long>(type: "INTEGER", nullable: false),
                    PartitionKey = table.Column<int>(type: "INTEGER", nullable: false),
                    StudyInstanceUid = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    SeriesInstanceUid = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    SopInstanceUid = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    SopClassUid = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    InstanceNumber = table.Column<int>(type: "INTEGER", nullable: true),
                    Version = table.Column<long>(type: "INTEGER", nullable: false),
                    OriginalVersion = table.Column<long>(type: "INTEGER", nullable: true),
                    TransferSyntaxUid = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    NumberOfFrames = table.Column<int>(type: "INTEGER", nullable: false),
                    HasPixelData = table.Column<bool>(type: "INTEGER", nullable: false),
                    ContentLength = table.Column<long>(type: "INTEGER", nullable: false),
                    MetadataJson = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastUpdated = table.Column<DateTime>(type: "TEXT", nullable: false)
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
                name: "IX_ChangeFeed_PartitionKey_StudyInstanceUid_SeriesInstanceUid_SopInstanceUid",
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
                name: "IX_Instances_PartitionKey_StudyInstanceUid_SeriesInstanceUid_SopInstanceUid",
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
