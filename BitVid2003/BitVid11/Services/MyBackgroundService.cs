using BitVid11.Data;
using BitVid11.Models;
using BitVid11.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Stripe;
using System;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using static System.Formats.Asn1.AsnWriter;

public class MyBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IWebHostEnvironment _env;


    public List<string> Videos { get; set; } = new List<string>();
    public List<string> Images { get; set; } = new List<string>();

    public MyBackgroundService(
        IServiceScopeFactory scopeFactory,
        IHttpClientFactory httpClientFactory,
        IWebHostEnvironment env
        )
    {
        _scopeFactory = scopeFactory;
        _httpClientFactory = httpClientFactory;
        _env = env;

    }

    private readonly string _mp4SourceFolder = @"C:\LTX-2-OPTIMIZED";
    private readonly string _mp4TargetFolder = @"C:\BitVidPremium17\BitVid2003\BitVid11\wwwroot\ltxvideo";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {

        var mp4MonitorTask = MonitorMp4Files(stoppingToken);

        //var MonitorLTXWorkLog = MonitorWorkLog2(stoppingToken);

        //_ = MonitorLTXWorkLog;
        _ = mp4MonitorTask; // keep it running in background

        while (!stoppingToken.IsCancellationRequested)
        {

            using var scope = _scopeFactory.CreateScope();

            var dbContext = scope.ServiceProvider
                .GetRequiredService<ApplicationDbContext>();   

            // check videojobs and image jobs both order by createdby (most recent and see if status is true) (start service and stop after complete)

            // allJobs is videojobs and imagejobs
            // Video and image jobs mapped to JobDto
            var videoJobs = await dbContext.VideoJobs
                .Where(v => v.Status == "received")
                .Select(v => new JobDto
                {
                    Id = v.Id,
                    UserId = v.UserId,
                    JobId = v.JobId,
                    Prompt = v.Prompt,
                    Status = v.Status,
                    UploadedImagePath = v.uploadedImagePath,
                    VideoPath = v.VideoPath,
                    FileName = v.FileName,
                    createdAt = v.CreatedAt,
                    JobType = v.jobType
                })
                .ToListAsync();

            // Image jobs mapped to JobDto
            var imageJobs = await dbContext.ImageJobs
                .Where(i => i.Status == "received")
                .Select(i => new JobDto
                {
                    Id = i.Id,
                    UserId = i.UserId,
                    JobId = i.JobId,
                    Prompt = i.Prompt,
                    Status = i.Status,
                    ImagePath = i.ImagePath,
                    VideoPath = null,
                    FileName = i.FileName,
                    createdAt = i.CreatedAt,
                    JobType = i.jobType
                })
                .ToListAsync();

            // Combine + sort by newest first
            var allJobs = videoJobs
                .Concat(imageJobs)
                .OrderBy(j => j.createdAt)
                .ToList();


            foreach (var job in allJobs)
            {
                // do something with each job
                if (job.JobType == "Video" && !GitBashLauncher.IsPortInUse(8000) && !GitBashLauncher.IsPortInUse(7860))
                {
                    // startup Video Service
                    GitBashLauncher.LaunchLtxApp();
                    await Task.Delay(TimeSpan.FromSeconds(15));
                    GitBashLauncher.LaunchLTXAPI();
                    await Task.Delay(TimeSpan.FromSeconds(15));
                    // Generate Video

                    try
                    {
                        await QueueJob(job.UploadedImagePath, job.Prompt, job, dbContext);
                    }
                    catch { }

                    // end video service (after video finishes generating
                }
                if(job.JobType == "Image" && !GitBashLauncher.IsPortInUse(8000) && !GitBashLauncher.IsPortInUse(7860) )
                {

                    Console.WriteLine(job.JobType);
                    Console.WriteLine(GitBashLauncher.IsPortInUse(8000));
                    Console.WriteLine(GitBashLauncher.IsPortInUse(7860));
                    // startup Image Service
                    GitBashLauncher.LaunchZImageTurboApp();

                    await Task.Delay(TimeSpan.FromSeconds(30));

                    var (fastApiUrl, apiKey) = ReadZImageConfig();

                    try
                    {
                        var client = _httpClientFactory.CreateClient();
                        var requestData = new { prompt = job.Prompt };

                        var request = new HttpRequestMessage(HttpMethod.Post, fastApiUrl)
                        {
                            Content = JsonContent.Create(requestData)
                        };
                        request.Headers.Add("x-api-key", apiKey);

                        var response = await client.SendAsync(request);
                        if (!response.IsSuccessStatusCode)
                        {
                            job.ImagePath = null;
                            return;
                        }

                        var json = await response.Content.ReadAsStringAsync();
                        Console.WriteLine("Response: " + json);
                        using var doc = JsonDocument.Parse(json);
                        if (doc.RootElement.TryGetProperty("path", out var pathElement))
                        {
                            string path = pathElement.GetString()!;
                            // Full URL to display image
                            string imagepath = fastApiUrl.Replace("/generate", "") + path;

                            var imageJobEntity = await dbContext.ImageJobs
                                .FirstOrDefaultAsync(x => x.Id == job.Id);

                            if (imageJobEntity != null)
                            {
                                imageJobEntity.ImagePath = path;
                                imageJobEntity.Status = "completed";

                                await dbContext.SaveChangesAsync();
                            }
                            

                            // end z image turbo service
                            GitBashLauncher.CloseProcess();

                        }
                    }
                    catch
                    {
                        job.ImagePath = null;
                    }

                    // end image service (after image finishes generating)
                }
            }

            await Task.Delay(1000, stoppingToken);
        }

    }


    public async Task QueueJob(string tempImageFilePath, string prompt, JobDto job, ApplicationDbContext dbContext)
    {
        var client = _httpClientFactory.CreateClient();
        using var content = new MultipartFormDataContent();
        content.Add(new StringContent(prompt), "prompt");

        if (!string.IsNullOrWhiteSpace(tempImageFilePath))
        {
            var physicalPat = Path.Combine(
                _env.WebRootPath,
                tempImageFilePath.TrimStart('/', '\\')
            );

            var physicalPath2 = Path.Combine(
                _env.WebRootPath,
                tempImageFilePath
                .Replace('/', Path.DirectorySeparatorChar)
                .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                );

            if (System.IO.File.Exists(physicalPath2))
            {
                var stream = System.IO.File.OpenRead(physicalPath2);
                var fileContent = new StreamContent(stream);
                fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");

                content.Add(fileContent, "reference", Path.GetFileName(physicalPath2));
            }
        }

        var pythonApiUrl = "http://localhost:8000/generate";
        var apiKey = "supersecretkey";
        client.DefaultRequestHeaders.TryAddWithoutValidation("x-api-key", apiKey);

        // send GENERATE VIDEO REQUEST
        var response = await client.PostAsync(pythonApiUrl, content);
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync();

        using var doc = JsonDocument.Parse(json);
        var jobId = doc.RootElement.GetProperty("result").GetString();

        Console.WriteLine("JobID: " + jobId);

        var imageJobEntity = await dbContext.VideoJobs
                                .FirstOrDefaultAsync(x => x.Id == job.Id);

        imageJobEntity.Status = "Queued";
        imageJobEntity.JobIdentification = jobId;

        var result = await dbContext.SaveChangesAsync();

        Console.WriteLine($"Rows affected: {result}");

    }


    private (string url, string apiKey) ReadZImageConfig()
    {
        string path = Path.Combine(_env.ContentRootPath, "Generator.json");
        if (!System.IO.File.Exists(path))
            return (null!, null!);

        string json = System.IO.File.ReadAllText(path);
        using var doc = JsonDocument.Parse(json);
        string url = doc.RootElement.GetProperty("ZImageApiUrl").GetString()!;
        string apiKey = doc.RootElement.GetProperty("ApiKey").GetString()!;
        return (url, apiKey);
    }

    private async Task MonitorMp4Files(CancellationToken stoppingToken)
    {
        // this process will hit every 5 seconds
        // this process will execute a task in 5 minutes after video generation takes place
       while (!stoppingToken.IsCancellationRequested)
       { 
            try
            {
                // @"C:\BitVidPremium5\BitVid2003\BitVid11\wwwroot\ltxvideo";
                if (!Directory.Exists(_mp4TargetFolder))
                    Directory.CreateDirectory(_mp4TargetFolder);

                // @"C:\LTX-2-OPTIMIZED";
                if (Directory.Exists(_mp4SourceFolder))
                {
                    // get all mp4 files in ltx 2 folder
                    var files = Directory.GetFiles(_mp4SourceFolder, "*.mp4");

                    foreach (var filePath in files)
                    {
                        // get the filename example : output_20260316_074014_bc50_
                        // gets console job id for example: --- STARTED JOB: bc50 ---
                        // only after file exists so 5 minutes after video generation begins
                        var fileName = Path.GetFileName(filePath);
                        // get the final path output
                        var destPath = Path.Combine(_mp4TargetFolder, fileName);

                        // Copy and paste
                        System.IO.File.Copy(filePath, destPath, true);
                        // then delete to avoid partial files
                        System.IO.File.Delete(filePath);

                        Console.WriteLine($"Moved MP4 file: {fileName}");

                        // Extract Job ID from filename
                        var match = System.Text.RegularExpressions.Regex.Match(fileName, @"_([a-zA-Z0-9]{4})_(?=\.mp4$)");

                        if (match.Success)
                        {
                            // gets job id last four for filename example: f342 or 3drt
                            string jobId = match.Groups[1].Value;
                            
                            using var scope = _scopeFactory.CreateScope();
                            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();


                            var job = await dbContext.VideoJobs
                                .FirstOrDefaultAsync(v => v.JobIdentification == jobId);

                            if (job != null)
                            {
                                job.Status = "Done";
                                job.VideoPath = Path.GetFileNameWithoutExtension(fileName);

                                await dbContext.SaveChangesAsync();

                                // stop ltx 2
                                GitBashLauncher.CloseProcess();

                                Console.WriteLine($"Job {jobId} updated to Done with video {fileName}");
                            }
                            else
                            {
                                Console.WriteLine($"No matching job for {jobId}");
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error moving MP4 files: {ex.Message}");
            }

            await Task.Delay(5000, stoppingToken);
       }
    }

    public class JobDto
    {
        public int Id { get; set; }
        public int UserId { get; set; }
        public string JobId { get; set; }
        public string Prompt { get; set; }
        public string Status { get; set; }
        public string ImagePath { get; set; }
        public string VideoPath { get; set; }
        public string FileName { get; set; }
        public DateTime createdAt { get; set; }
        public string JobType { get; set; }
        public string UploadedImagePath { get; set; } = null;

    }

}