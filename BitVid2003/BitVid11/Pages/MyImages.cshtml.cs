using BitVid11.Data;
using BitVid11.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace BitVid11.Pages
{
    public class MyImagesModel : PageModel
    {

        private readonly ApplicationDbContext _dbContext;

        public List<string> Images { get; set; } = new List<string>();

        public MyImagesModel(ApplicationDbContext dbContext)
        {
            _dbContext = dbContext;
        }

        public async Task OnGetAsync()
        {
            int userId = 0;

            var userIdClaim = User.FindFirst("UserId");
            if (userIdClaim != null)
            {
                int.TryParse(userIdClaim.Value, out userId);
            }
            else
            {
                // fallback to cookie
                if (Request.Cookies.ContainsKey("UserId"))
                {
                    int.TryParse(Request.Cookies["UserId"], out userId);
                }
            }
            if (userId == 0)
            {
                // Not logged in
                return;
            }


            var imagejobs = await _dbContext.ImageJobs
                .Where(v => v.UserId == userId && v.Status == "completed")
                .ToListAsync();

            foreach (var job in imagejobs)
            {
                if (!string.IsNullOrEmpty(job.ImagePath))
                {
                    var fileName = Path.GetFileName(job.ImagePath);

                    Images.Add("/zimage/" + fileName);
                }
            }
        }


    }
}
