namespace BitVid11.Models
{
    public class ImageJob
    {
        public int Id { get; set; }
        public int UserId { get; set; }
        public string JobId { get; set; }
        public string Prompt { get; set; }
        public string Status { get; set; }
        public string? ImagePath { get; set; }
        public string? FileName { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public string jobType { get; set; } = "Image";
    }
}
