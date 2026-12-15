using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gaeco.ExcelImporter.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "access_checkpoint",
                columns: table => new
                {
                    topic = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    partition = table.Column<int>(type: "integer", nullable: false),
                    next_offset = table.Column<long>(type: "bigint", nullable: false),
                    topic_id = table.Column<string>(type: "text", nullable: true),
                    generation = table.Column<long>(type: "bigint", nullable: false),
                    rebuilding = table.Column<bool>(type: "boolean", nullable: false),
                    consumer_group = table.Column<string>(type: "text", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_access_checkpoint", x => new { x.topic, x.partition });
                });

            migrationBuilder.CreateTable(
                name: "access_classification_rights",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    classification_identifier = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    properties = table.Column<string>(type: "jsonb", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    generation = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_access_classification_rights", x => new { x.use_case_id, x.user_group_id, x.classification_identifier });
                });

            migrationBuilder.CreateTable(
                name: "access_classification_rights_rebuild",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    classification_identifier = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    content_hash = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_access_classification_rights_rebuild", x => new { x.use_case_id, x.user_group_id, x.classification_identifier });
                });

            migrationBuilder.CreateTable(
                name: "access_user_group",
                columns: table => new
                {
                    user_group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    path = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    generation = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_access_user_group", x => x.user_group_id);
                });

            migrationBuilder.CreateTable(
                name: "access_user_group_rebuild",
                columns: table => new
                {
                    user_group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_access_user_group_rebuild", x => x.user_group_id);
                });

            migrationBuilder.CreateTable(
                name: "guideline_checkpoint",
                columns: table => new
                {
                    topic = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    partition = table.Column<int>(type: "integer", nullable: false),
                    next_offset = table.Column<long>(type: "bigint", nullable: false),
                    topic_id = table.Column<string>(type: "text", nullable: true),
                    generation = table.Column<long>(type: "bigint", nullable: false),
                    rebuilding = table.Column<bool>(type: "boolean", nullable: false),
                    consumer_group = table.Column<string>(type: "text", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_guideline_checkpoint", x => new { x.topic, x.partition });
                });

            migrationBuilder.CreateTable(
                name: "guideline_classification",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    identifier = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    id = table.Column<string>(type: "text", nullable: true),
                    name = table.Column<string>(type: "text", nullable: true),
                    description = table.Column<string>(type: "text", nullable: true),
                    definition = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: true),
                    version = table.Column<string>(type: "text", nullable: true),
                    code = table.Column<string>(type: "text", nullable: true),
                    parent = table.Column<string>(type: "text", nullable: true),
                    children = table.Column<string>(type: "jsonb", nullable: true),
                    property_count = table.Column<int>(type: "integer", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    generation = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_guideline_classification", x => new { x.guideline_id, x.identifier });
                });

            migrationBuilder.CreateTable(
                name: "guideline_classification_property",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    classification_identifier = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    position = table.Column<int>(type: "integer", nullable: false),
                    id = table.Column<string>(type: "text", nullable: true),
                    identifier = table.Column<string>(type: "text", nullable: true),
                    definition = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: true),
                    version = table.Column<string>(type: "text", nullable: true),
                    is_required = table.Column<bool>(type: "boolean", nullable: false),
                    is_readonly = table.Column<bool>(type: "boolean", nullable: false),
                    sort_number = table.Column<int>(type: "integer", nullable: false),
                    default_value = table.Column<string>(type: "text", nullable: true),
                    reference = table.Column<string>(type: "text", nullable: true),
                    property_identifier = table.Column<string>(type: "text", nullable: true, collation: "C"),
                    property_set_identifier = table.Column<string>(type: "text", nullable: true, collation: "C"),
                    unkeyed_property = table.Column<string>(type: "jsonb", nullable: true),
                    unkeyed_property_set = table.Column<string>(type: "jsonb", nullable: true),
                    has_assignment = table.Column<bool>(type: "boolean", nullable: false),
                    assignment_id = table.Column<string>(type: "text", nullable: true),
                    assignment_kind = table.Column<string>(type: "text", nullable: true),
                    assignment_min = table.Column<string>(type: "text", nullable: true),
                    assignment_min_is_inclusive = table.Column<bool>(type: "boolean", nullable: false),
                    assignment_max = table.Column<string>(type: "text", nullable: true),
                    assignment_max_is_inclusive = table.Column<bool>(type: "boolean", nullable: false),
                    assignment_selected_enum_id = table.Column<string>(type: "text", nullable: true),
                    assignment_free_text_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    has_assignment_parent = table.Column<bool>(type: "boolean", nullable: false),
                    assignment_parent_classification_identifier = table.Column<string>(type: "text", nullable: true),
                    assignment_parent_classification_property_id = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_guideline_classification_property", x => new { x.guideline_id, x.classification_identifier, x.position });
                });

            migrationBuilder.CreateTable(
                name: "guideline_classification_rebuild",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    identifier = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    content_hash = table.Column<string>(type: "text", nullable: true),
                    property_identifiers = table.Column<string[]>(type: "text[]", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_guideline_classification_rebuild", x => new { x.guideline_id, x.identifier });
                });

            migrationBuilder.CreateTable(
                name: "guideline_guideline",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    schema_version = table.Column<string>(type: "text", nullable: true),
                    guideline_element_id = table.Column<string>(type: "text", nullable: true),
                    guideline_identifier = table.Column<string>(type: "text", nullable: true),
                    guideline_name = table.Column<string>(type: "text", nullable: true),
                    guideline_description = table.Column<string>(type: "text", nullable: true),
                    guideline_definition = table.Column<string>(type: "text", nullable: true),
                    guideline_status = table.Column<string>(type: "text", nullable: true),
                    guideline_version = table.Column<string>(type: "text", nullable: true),
                    domain_id = table.Column<string>(type: "text", nullable: true),
                    domain_identifier = table.Column<string>(type: "text", nullable: true),
                    domain_name = table.Column<string>(type: "text", nullable: true),
                    domain_description = table.Column<string>(type: "text", nullable: true),
                    domain_definition = table.Column<string>(type: "text", nullable: true),
                    domain_status = table.Column<string>(type: "text", nullable: true),
                    domain_version = table.Column<string>(type: "text", nullable: true),
                    complex_data = table.Column<string>(type: "jsonb", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    publication_version = table.Column<long>(type: "bigint", nullable: false),
                    generation = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_guideline_guideline", x => x.guideline_id);
                });

            migrationBuilder.CreateTable(
                name: "guideline_guideline_rebuild",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: true),
                    name = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_guideline_guideline_rebuild", x => x.guideline_id);
                });

            migrationBuilder.CreateTable(
                name: "guideline_property",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    identifier = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    id = table.Column<string>(type: "text", nullable: true),
                    name = table.Column<string>(type: "text", nullable: true),
                    description = table.Column<string>(type: "text", nullable: true),
                    definition = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: true),
                    version = table.Column<string>(type: "text", nullable: true),
                    kind = table.Column<string>(type: "text", nullable: false),
                    storage_type = table.Column<string>(type: "text", nullable: true),
                    unit_type = table.Column<string>(type: "text", nullable: true),
                    unit_abbreviation = table.Column<string>(type: "text", nullable: true),
                    code = table.Column<string>(type: "text", nullable: true),
                    min = table.Column<string>(type: "text", nullable: true),
                    min_is_inclusive = table.Column<bool>(type: "boolean", nullable: false),
                    max = table.Column<string>(type: "text", nullable: true),
                    max_is_inclusive = table.Column<bool>(type: "boolean", nullable: false),
                    enums = table.Column<string>(type: "jsonb", nullable: true),
                    item = table.Column<string>(type: "jsonb", nullable: true),
                    level = table.Column<int>(type: "integer", nullable: false),
                    referenced_only = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_guideline_property", x => new { x.guideline_id, x.identifier });
                });

            migrationBuilder.CreateTable(
                name: "guideline_property_references",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    identifier = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_guideline_property_references", x => new { x.guideline_id, x.identifier });
                });

            migrationBuilder.CreateTable(
                name: "guideline_property_set",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    identifier = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    id = table.Column<string>(type: "text", nullable: true),
                    name = table.Column<string>(type: "text", nullable: true),
                    description = table.Column<string>(type: "text", nullable: true),
                    definition = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: true),
                    version = table.Column<string>(type: "text", nullable: true),
                    referenced_only = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_guideline_property_set", x => new { x.guideline_id, x.identifier });
                });

            migrationBuilder.CreateTable(
                name: "guideline_property_set_references",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    identifier = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_guideline_property_set_references", x => new { x.guideline_id, x.identifier });
                });

            migrationBuilder.CreateTable(
                name: "import_batches",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ImportSourceId = table.Column<Guid>(type: "uuid", nullable: false),
                    UseCaseId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    FileName = table.Column<string>(type: "text", nullable: false),
                    Actor = table.Column<string>(type: "text", nullable: true),
                    Reasons = table.Column<List<string>>(type: "text[]", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_import_batches", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "import_sources",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UseCaseId = table.Column<Guid>(type: "uuid", nullable: false),
                    FileName = table.Column<string>(type: "text", nullable: false),
                    MappingFileName = table.Column<string>(type: "text", nullable: false),
                    MappingDocument = table.Column<byte[]>(type: "bytea", nullable: true),
                    SheetName = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_import_sources", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "node_identities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UseCaseId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClassificationIdentifier = table.Column<string>(type: "text", nullable: false),
                    SourceId = table.Column<string>(type: "text", nullable: false),
                    NodeId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_node_identities", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ontology_checkpoint",
                columns: table => new
                {
                    topic = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    partition = table.Column<int>(type: "integer", nullable: false),
                    next_offset = table.Column<long>(type: "bigint", nullable: false),
                    topic_id = table.Column<string>(type: "text", nullable: true),
                    generation = table.Column<long>(type: "bigint", nullable: false),
                    rebuilding = table.Column<bool>(type: "boolean", nullable: false),
                    consumer_group = table.Column<string>(type: "text", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ontology_checkpoint", x => new { x.topic, x.partition });
                });

            migrationBuilder.CreateTable(
                name: "ontology_class",
                columns: table => new
                {
                    ontology_id = table.Column<Guid>(type: "uuid", nullable: false),
                    uri = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    label = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ontology_class", x => new { x.ontology_id, x.uri });
                });

            migrationBuilder.CreateTable(
                name: "ontology_ontology",
                columns: table => new
                {
                    ontology_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    generation = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ontology_ontology", x => x.ontology_id);
                });

            migrationBuilder.CreateTable(
                name: "ontology_ontology_rebuild",
                columns: table => new
                {
                    ontology_id = table.Column<Guid>(type: "uuid", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ontology_ontology_rebuild", x => x.ontology_id);
                });

            migrationBuilder.CreateTable(
                name: "ontology_predicate",
                columns: table => new
                {
                    ontology_id = table.Column<Guid>(type: "uuid", nullable: false),
                    uri = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    label = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ontology_predicate", x => new { x.ontology_id, x.uri });
                });

            migrationBuilder.CreateTable(
                name: "ontology_relation_class",
                columns: table => new
                {
                    ontology_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_uri = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    role = table.Column<string>(type: "character varying(1)", maxLength: 1, nullable: false),
                    class_uri = table.Column<string>(type: "text", nullable: false, collation: "C")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ontology_relation_class", x => new { x.ontology_id, x.property_uri, x.role, x.class_uri });
                });

            migrationBuilder.CreateTable(
                name: "ontology_subclass_of",
                columns: table => new
                {
                    ontology_id = table.Column<Guid>(type: "uuid", nullable: false),
                    class_uri = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    parent_uri = table.Column<string>(type: "text", nullable: false, collation: "C")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ontology_subclass_of", x => new { x.ontology_id, x.class_uri, x.parent_uri });
                });

            migrationBuilder.CreateTable(
                name: "usecase_checkpoint",
                columns: table => new
                {
                    topic = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    partition = table.Column<int>(type: "integer", nullable: false),
                    next_offset = table.Column<long>(type: "bigint", nullable: false),
                    topic_id = table.Column<string>(type: "text", nullable: true),
                    generation = table.Column<long>(type: "bigint", nullable: false),
                    rebuilding = table.Column<bool>(type: "boolean", nullable: false),
                    consumer_group = table.Column<string>(type: "text", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_usecase_checkpoint", x => new { x.topic, x.partition });
                });

            migrationBuilder.CreateTable(
                name: "usecase_use_case",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    generation = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_usecase_use_case", x => x.use_case_id);
                });

            migrationBuilder.CreateTable(
                name: "usecase_use_case_rebuild",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_usecase_use_case_rebuild", x => x.use_case_id);
                });

            migrationBuilder.CreateTable(
                name: "sent_nodes",
                columns: table => new
                {
                    ImportSourceId = table.Column<Guid>(type: "uuid", nullable: false),
                    NodeId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClassificationIdentifier = table.Column<string>(type: "text", nullable: false),
                    SourceId = table.Column<string>(type: "text", nullable: false),
                    ValuesJson = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sent_nodes", x => new { x.ImportSourceId, x.NodeId });
                    table.ForeignKey(
                        name: "FK_sent_nodes_import_sources_ImportSourceId",
                        column: x => x.ImportSourceId,
                        principalTable: "import_sources",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "sent_relations",
                columns: table => new
                {
                    ImportSourceId = table.Column<Guid>(type: "uuid", nullable: false),
                    SubjectNodeId = table.Column<Guid>(type: "uuid", nullable: false),
                    PropertyUri = table.Column<string>(type: "text", nullable: false),
                    ObjectNodeId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sent_relations", x => new { x.ImportSourceId, x.SubjectNodeId, x.PropertyUri, x.ObjectNodeId });
                    table.ForeignKey(
                        name: "FK_sent_relations_import_sources_ImportSourceId",
                        column: x => x.ImportSourceId,
                        principalTable: "import_sources",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_access_classification_rights_classification_identifier",
                table: "access_classification_rights",
                column: "classification_identifier");

            migrationBuilder.CreateIndex(
                name: "IX_access_user_group_path",
                table: "access_user_group",
                column: "path");

            migrationBuilder.CreateIndex(
                name: "IX_guideline_classification_identifier",
                table: "guideline_classification",
                column: "identifier");

            migrationBuilder.CreateIndex(
                name: "IX_import_batches_ImportSourceId_Status",
                table: "import_batches",
                columns: new[] { "ImportSourceId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_import_batches_UseCaseId",
                table: "import_batches",
                column: "UseCaseId");

            migrationBuilder.CreateIndex(
                name: "IX_import_sources_UseCaseId",
                table: "import_sources",
                column: "UseCaseId");

            migrationBuilder.CreateIndex(
                name: "IX_node_identities_UseCaseId_ClassificationIdentifier_SourceId",
                table: "node_identities",
                columns: new[] { "UseCaseId", "ClassificationIdentifier", "SourceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ontology_class_uri",
                table: "ontology_class",
                column: "uri");

            migrationBuilder.CreateIndex(
                name: "IX_ontology_relation_class_class_uri_role",
                table: "ontology_relation_class",
                columns: new[] { "class_uri", "role" });

            migrationBuilder.CreateIndex(
                name: "IX_ontology_subclass_of_class_uri",
                table: "ontology_subclass_of",
                column: "class_uri");

            // Fresh statistics for the planner.
            migrationBuilder.Sql("ANALYZE");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "access_checkpoint");

            migrationBuilder.DropTable(
                name: "access_classification_rights");

            migrationBuilder.DropTable(
                name: "access_classification_rights_rebuild");

            migrationBuilder.DropTable(
                name: "access_user_group");

            migrationBuilder.DropTable(
                name: "access_user_group_rebuild");

            migrationBuilder.DropTable(
                name: "guideline_checkpoint");

            migrationBuilder.DropTable(
                name: "guideline_classification");

            migrationBuilder.DropTable(
                name: "guideline_classification_property");

            migrationBuilder.DropTable(
                name: "guideline_classification_rebuild");

            migrationBuilder.DropTable(
                name: "guideline_guideline");

            migrationBuilder.DropTable(
                name: "guideline_guideline_rebuild");

            migrationBuilder.DropTable(
                name: "guideline_property");

            migrationBuilder.DropTable(
                name: "guideline_property_references");

            migrationBuilder.DropTable(
                name: "guideline_property_set");

            migrationBuilder.DropTable(
                name: "guideline_property_set_references");

            migrationBuilder.DropTable(
                name: "import_batches");

            migrationBuilder.DropTable(
                name: "node_identities");

            migrationBuilder.DropTable(
                name: "ontology_checkpoint");

            migrationBuilder.DropTable(
                name: "ontology_class");

            migrationBuilder.DropTable(
                name: "ontology_ontology");

            migrationBuilder.DropTable(
                name: "ontology_ontology_rebuild");

            migrationBuilder.DropTable(
                name: "ontology_predicate");

            migrationBuilder.DropTable(
                name: "ontology_relation_class");

            migrationBuilder.DropTable(
                name: "ontology_subclass_of");

            migrationBuilder.DropTable(
                name: "sent_nodes");

            migrationBuilder.DropTable(
                name: "sent_relations");

            migrationBuilder.DropTable(
                name: "usecase_checkpoint");

            migrationBuilder.DropTable(
                name: "usecase_use_case");

            migrationBuilder.DropTable(
                name: "usecase_use_case_rebuild");

            migrationBuilder.DropTable(
                name: "import_sources");
        }
    }
}
