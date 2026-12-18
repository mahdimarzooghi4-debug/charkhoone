using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261218140000_AddPlatformSettings")]
public sealed class AddPlatformSettings : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE admin_runtime_settings (
            "Key" varchar(40) PRIMARY KEY,
            "Revision" integer NOT NULL CHECK ("Revision" > 0),
            "Value" jsonb NOT NULL CHECK (jsonb_typeof("Value") = 'object')
        );
        INSERT INTO admin_runtime_settings ("Key","Revision","Value") VALUES
            ('general',1,'{"name":"چارخونه","supportEmail":"info@char-khoone.ir","supportPhone":"+982166485374","acceptNewCases":true,"acceptNewRegistration":true,"maintenance":false,"maintenanceMessage":""}'),
            ('website-draft',1,'{"heroTitle":"همراه مالک، حامی مستأجر","heroBody":"چارخونه، مسیر تأمین اعتبار ودیعه، مدیریت پرداخت و ارتباط میان مستأجر، مالک و شرکای مالی را در یک بستر شفاف و یکپارچه ساده‌تر می‌کند.","audienceTitle":"چارخونه برای چه کسانی است؟","processTitle":"چارخونه چطور کار می‌کند؟","benefitsTitle":"چرا چارخونه؟","ctaTitle":"خانه، با یک مسیر مالی مطمئن‌تر","address":"تهران، خیابان انقلاب، خیابان رازی، کوچه شهبازیان، پلاک ۲۲"}'),
            ('website-live',1,'{"heroTitle":"همراه مالک، حامی مستأجر","heroBody":"چارخونه، مسیر تأمین اعتبار ودیعه، مدیریت پرداخت و ارتباط میان مستأجر، مالک و شرکای مالی را در یک بستر شفاف و یکپارچه ساده‌تر می‌کند.","audienceTitle":"چارخونه برای چه کسانی است؟","processTitle":"چارخونه چطور کار می‌کند؟","benefitsTitle":"چرا چارخونه؟","ctaTitle":"خانه، با یک مسیر مالی مطمئن‌تر","address":"تهران، خیابان انقلاب، خیابان رازی، کوچه شهبازیان، پلاک ۲۲"}');
        """);
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$ BEGIN
            IF EXISTS (SELECT 1 FROM admin_runtime_settings WHERE "Revision" > 1) THEN
                RAISE EXCEPTION 'Export settings before rollback';
            END IF;
        END; $$;
        DROP TABLE admin_runtime_settings;
        """);
}
