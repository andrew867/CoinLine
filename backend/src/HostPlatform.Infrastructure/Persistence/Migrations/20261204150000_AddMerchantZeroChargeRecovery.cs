using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HostPlatform.Infrastructure.Persistence.Migrations;

public partial class AddMerchantZeroChargeRecovery : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(name: "Operation", table: "MerchantCaptureIntents", type: "integer", nullable: false, defaultValue: 0);
        migrationBuilder.AddColumn<DateTime>(name: "ReleasedAtUtc", table: "MerchantCaptureIntents", type: "timestamp with time zone", nullable: true);
        migrationBuilder.DropCheckConstraint(name: "CK_MerchantCaptureIntent_State", table: "MerchantCaptureIntents");
        migrationBuilder.AddCheckConstraint(name: "CK_MerchantCaptureIntent_State", table: "MerchantCaptureIntents",
            sql: "\"AttemptCount\" >= 0 AND \"Status\" BETWEEN 0 AND 3");
        migrationBuilder.AddCheckConstraint(name: "CK_MerchantCaptureIntent_Operation", table: "MerchantCaptureIntents",
            sql: "\"Operation\" BETWEEN 0 AND 1 AND (\"Status\" <> 3 OR \"Operation\" = 1) AND (\"Status\" <> 1 OR \"Operation\" = 0)");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Recovery receipts must be exported and reconciled before a schema downgrade.
        migrationBuilder.Sql("""
            DO $$ BEGIN
                IF EXISTS (SELECT 1 FROM "MerchantCaptureIntents" WHERE "Operation" <> 0) THEN
                    RAISE EXCEPTION 'Merchant recovery history prevents this downgrade.';
                END IF;
            END $$;
            """);
        migrationBuilder.DropCheckConstraint(name: "CK_MerchantCaptureIntent_Operation", table: "MerchantCaptureIntents");
        migrationBuilder.DropCheckConstraint(name: "CK_MerchantCaptureIntent_State", table: "MerchantCaptureIntents");
        migrationBuilder.DropColumn(name: "ReleasedAtUtc", table: "MerchantCaptureIntents");
        migrationBuilder.DropColumn(name: "Operation", table: "MerchantCaptureIntents");
        migrationBuilder.AddCheckConstraint(name: "CK_MerchantCaptureIntent_State", table: "MerchantCaptureIntents",
            sql: "\"AttemptCount\" >= 0 AND \"Status\" BETWEEN 0 AND 2");
    }
}
