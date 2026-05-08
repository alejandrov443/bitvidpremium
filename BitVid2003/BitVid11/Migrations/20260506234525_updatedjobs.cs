using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BitVid11.Migrations
{
    /// <inheritdoc />
    public partial class updatedjobs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "jobType",
                table: "VideoJobs",
                type: "longtext",
                nullable: false);

            migrationBuilder.AddColumn<string>(
                name: "jobType",
                table: "ImageJobs",
                type: "longtext",
                nullable: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "jobType",
                table: "VideoJobs");

            migrationBuilder.DropColumn(
                name: "jobType",
                table: "ImageJobs");
        }
    }
}
