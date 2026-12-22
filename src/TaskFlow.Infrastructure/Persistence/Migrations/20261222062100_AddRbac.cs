using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace TaskFlow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRbac : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Permissions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Permissions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RolePermissions",
                columns: table => new
                {
                    RoleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PermissionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RolePermissions", x => new { x.RoleId, x.PermissionId });
                    table.ForeignKey(
                        name: "FK_RolePermissions_AspNetRoles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "AspNetRoles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RolePermissions_Permissions_PermissionId",
                        column: x => x.PermissionId,
                        principalTable: "Permissions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "UserPermissions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PermissionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GrantedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    GrantedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RevokedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RevokedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserPermissions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UserPermissions_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_UserPermissions_Permissions_PermissionId",
                        column: x => x.PermissionId,
                        principalTable: "Permissions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "Permissions",
                columns: new[] { "Id", "Code", "Description" },
                values: new object[,]
                {
                    { new Guid("00000001-0a06-0000-0000-000000000000"), "Rbac.Read", "Read RBAC administration views (roles, permissions, mappings, assignments, grants)." },
                    { new Guid("00000002-0a06-0000-0000-000000000000"), "Users.Manage", "Manage user accounts." },
                    { new Guid("00000003-0a06-0000-0000-000000000000"), "Roles.Assign", "Assign or remove ordinary roles for ordinary users." },
                    { new Guid("00000004-0a06-0000-0000-000000000000"), "Roles.AssignPrivileged", "Assign or remove privileged roles (requires step-up)." },
                    { new Guid("00000005-0a06-0000-0000-000000000000"), "RolePermissions.Manage", "Manage ordinary role permission mappings within the role ceiling." },
                    { new Guid("00000006-0a06-0000-0000-000000000000"), "Grants.Manage", "Administer time-limited exceptional grants (requires step-up)." },
                    { new Guid("00000007-0a06-0000-0000-000000000000"), "Projects.Create", "Create projects." },
                    { new Guid("00000008-0a06-0000-0000-000000000000"), "Projects.Read", "Read projects." },
                    { new Guid("00000009-0a06-0000-0000-000000000000"), "Projects.Update", "Update projects." },
                    { new Guid("0000000a-0a06-0000-0000-000000000000"), "Projects.Delete", "Delete projects." },
                    { new Guid("0000000b-0a06-0000-0000-000000000000"), "Members.Manage", "Manage project members." },
                    { new Guid("0000000c-0a06-0000-0000-000000000000"), "Tasks.Create", "Create tasks." },
                    { new Guid("0000000d-0a06-0000-0000-000000000000"), "Tasks.Read", "Read tasks." },
                    { new Guid("0000000e-0a06-0000-0000-000000000000"), "Tasks.Assign", "Assign tasks." },
                    { new Guid("0000000f-0a06-0000-0000-000000000000"), "Tasks.Update", "Update tasks." }
                });

            migrationBuilder.InsertData(
                table: "RolePermissions",
                columns: new[] { "PermissionId", "RoleId" },
                values: new object[,]
                {
                    { new Guid("00000001-0a06-0000-0000-000000000000"), new Guid("00000001-0000-0000-0000-000000000000") },
                    { new Guid("00000002-0a06-0000-0000-000000000000"), new Guid("00000001-0000-0000-0000-000000000000") },
                    { new Guid("00000003-0a06-0000-0000-000000000000"), new Guid("00000001-0000-0000-0000-000000000000") },
                    { new Guid("00000004-0a06-0000-0000-000000000000"), new Guid("00000001-0000-0000-0000-000000000000") },
                    { new Guid("00000005-0a06-0000-0000-000000000000"), new Guid("00000001-0000-0000-0000-000000000000") },
                    { new Guid("00000006-0a06-0000-0000-000000000000"), new Guid("00000001-0000-0000-0000-000000000000") },
                    { new Guid("00000001-0a06-0000-0000-000000000000"), new Guid("00000002-0000-0000-0000-000000000000") },
                    { new Guid("00000002-0a06-0000-0000-000000000000"), new Guid("00000002-0000-0000-0000-000000000000") },
                    { new Guid("00000003-0a06-0000-0000-000000000000"), new Guid("00000002-0000-0000-0000-000000000000") },
                    { new Guid("00000005-0a06-0000-0000-000000000000"), new Guid("00000002-0000-0000-0000-000000000000") },
                    { new Guid("00000007-0a06-0000-0000-000000000000"), new Guid("00000003-0000-0000-0000-000000000000") },
                    { new Guid("00000008-0a06-0000-0000-000000000000"), new Guid("00000003-0000-0000-0000-000000000000") },
                    { new Guid("00000009-0a06-0000-0000-000000000000"), new Guid("00000003-0000-0000-0000-000000000000") },
                    { new Guid("0000000a-0a06-0000-0000-000000000000"), new Guid("00000003-0000-0000-0000-000000000000") },
                    { new Guid("0000000b-0a06-0000-0000-000000000000"), new Guid("00000003-0000-0000-0000-000000000000") },
                    { new Guid("0000000c-0a06-0000-0000-000000000000"), new Guid("00000003-0000-0000-0000-000000000000") },
                    { new Guid("0000000d-0a06-0000-0000-000000000000"), new Guid("00000003-0000-0000-0000-000000000000") },
                    { new Guid("0000000e-0a06-0000-0000-000000000000"), new Guid("00000003-0000-0000-0000-000000000000") },
                    { new Guid("0000000f-0a06-0000-0000-000000000000"), new Guid("00000003-0000-0000-0000-000000000000") },
                    { new Guid("00000008-0a06-0000-0000-000000000000"), new Guid("00000004-0000-0000-0000-000000000000") },
                    { new Guid("0000000c-0a06-0000-0000-000000000000"), new Guid("00000004-0000-0000-0000-000000000000") },
                    { new Guid("0000000d-0a06-0000-0000-000000000000"), new Guid("00000004-0000-0000-0000-000000000000") },
                    { new Guid("0000000e-0a06-0000-0000-000000000000"), new Guid("00000004-0000-0000-0000-000000000000") },
                    { new Guid("0000000f-0a06-0000-0000-000000000000"), new Guid("00000004-0000-0000-0000-000000000000") },
                    { new Guid("00000008-0a06-0000-0000-000000000000"), new Guid("00000005-0000-0000-0000-000000000000") },
                    { new Guid("0000000d-0a06-0000-0000-000000000000"), new Guid("00000005-0000-0000-0000-000000000000") },
                    { new Guid("0000000f-0a06-0000-0000-000000000000"), new Guid("00000005-0000-0000-0000-000000000000") },
                    { new Guid("00000008-0a06-0000-0000-000000000000"), new Guid("00000006-0000-0000-0000-000000000000") },
                    { new Guid("0000000d-0a06-0000-0000-000000000000"), new Guid("00000006-0000-0000-0000-000000000000") }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Permissions_Code",
                table: "Permissions",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RolePermissions_PermissionId",
                table: "RolePermissions",
                column: "PermissionId");

            migrationBuilder.CreateIndex(
                name: "IX_UserPermissions_PermissionId",
                table: "UserPermissions",
                column: "PermissionId");

            migrationBuilder.CreateIndex(
                name: "IX_UserPermissions_UserId_PermissionId_Active",
                table: "UserPermissions",
                columns: new[] { "UserId", "PermissionId" },
                unique: true,
                filter: "[RevokedAtUtc] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_UserPermissions_UserId_RevokedAtUtc",
                table: "UserPermissions",
                columns: new[] { "UserId", "RevokedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RolePermissions");

            migrationBuilder.DropTable(
                name: "UserPermissions");

            migrationBuilder.DropTable(
                name: "Permissions");
        }
    }
}
