using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BettingService.Migrations
{
    /// <summary>
    /// Review finding #20, phase 3: betting-service no longer keeps copies of accounts-service's
    /// customers and agents. Drops Agents, AgentPermissions, Customers, CustomerBalances,
    /// CustomerLimits and the old Transactions table. Wagers and shades keep their
    /// accounts-service ids (phase 2). There is no real data (decision 3); the copies hold
    /// nothing accounts-service does not, so no backup is taken. The modernized betting-service
    /// never wrote Transactions (money is in accounts-service's ledger), but a database loaded by
    /// other tooling might have, so the migration checks it is empty before dropping it.
    /// <para>
    /// Hand-written like <see cref="AccountsServiceIds"/>: <c>migrations add</c> would also pick up
    /// the model snapshot's older drift. <c>Down</c> recreates the tables empty, as InitialCreate
    /// defined them.
    /// </para>
    /// </summary>
    public partial class DropAccountsCopies : Migration
    {
        public const string Id = "20261205150000_DropAccountsCopies";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Never written by the modernized service; refuse rather than drop money rows that some
            // other tool may have loaded.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [Transactions])
                    THROW 50022, 'DropAccountsCopies: betting Transactions has rows. Move them to the accounts-service ledger before dropping. See docs/plans/finding-20-single-source-of-truth.md, phase 3.', 1;
                """);

            // Dependents first: AgentPermissions -> Agents; balances, limits, transactions -> Customers -> Agents.
            migrationBuilder.DropTable(name: "AgentPermissions");
            migrationBuilder.DropTable(name: "CustomerBalances");
            migrationBuilder.DropTable(name: "CustomerLimits");
            migrationBuilder.DropTable(name: "Transactions");
            migrationBuilder.DropTable(name: "Customers");
            migrationBuilder.DropTable(name: "Agents");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Agents",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoginName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    PasswordHash = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Email = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ParentAgentId = table.Column<int>(type: "int", nullable: true),
                    AgentType = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Agents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Agents_Agents_ParentAgentId",
                        column: x => x.ParentAgentId,
                        principalTable: "Agents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AgentPermissions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AgentId = table.Column<int>(type: "int", nullable: false),
                    PermissionKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    IsGranted = table.Column<bool>(type: "bit", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentPermissions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AgentPermissions_Agents_AgentId",
                        column: x => x.AgentId,
                        principalTable: "Agents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Customers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoginName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    PasswordHash = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    FirstName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    LastName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Email = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Phone = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    AgentId = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    IsVip = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Customers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Customers_Agents_AgentId",
                        column: x => x.AgentId,
                        principalTable: "Agents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CustomerBalances",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    Balance = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    CreditLimit = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    TemporaryCreditLimit = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    CasinoBalance = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    FreePlaysBalance = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    LastUpdated = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerBalances", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CustomerBalances_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CustomerLimits",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    MaxWagerStraight = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    MaxWagerParlay = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    MaxWagerTeaser = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    MaxWagerIfBet = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    MaxWagerReverse = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    MinWager = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    MaxWinPerTicket = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    AllowStraight = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    AllowParlay = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    AllowTeaser = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    AllowIfBet = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    AllowReverse = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    AllowCasino = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    AllowLottery = table.Column<bool>(type: "bit", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerLimits", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CustomerLimits_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Transactions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    TransactionType = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    BalanceBefore = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    BalanceAfter = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RelatedWagerId = table.Column<int>(type: "int", nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Transactions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Transactions_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Transactions_Wagers_RelatedWagerId",
                        column: x => x.RelatedWagerId,
                        principalTable: "Wagers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(name: "IX_AgentPermissions_AgentId",     table: "AgentPermissions", column: "AgentId");
            migrationBuilder.CreateIndex(name: "IX_Agents_LoginName",              table: "Agents",           column: "LoginName", unique: true);
            migrationBuilder.CreateIndex(name: "IX_Agents_ParentAgentId",          table: "Agents",           column: "ParentAgentId");
            migrationBuilder.CreateIndex(name: "IX_CustomerBalances_CustomerId",   table: "CustomerBalances", column: "CustomerId", unique: true);
            migrationBuilder.CreateIndex(name: "IX_CustomerLimits_CustomerId",     table: "CustomerLimits",   column: "CustomerId", unique: true);
            migrationBuilder.CreateIndex(name: "IX_Customers_AgentId",             table: "Customers",        column: "AgentId");
            migrationBuilder.CreateIndex(name: "IX_Customers_LoginName",           table: "Customers",        column: "LoginName", unique: true);
            migrationBuilder.CreateIndex(name: "IX_Transactions_CustomerId",       table: "Transactions",     column: "CustomerId");
            migrationBuilder.CreateIndex(name: "IX_Transactions_CreatedAt",        table: "Transactions",     column: "CreatedAt");
            migrationBuilder.CreateIndex(name: "IX_Transactions_RelatedWagerId",   table: "Transactions",     column: "RelatedWagerId");
        }
    }
}
