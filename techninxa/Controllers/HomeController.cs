using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Authentication;
using System.Security.Claims;
using Microsoft.AspNetCore.RateLimiting;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using System.Text.RegularExpressions;
using techninxa.Models;
using Techninxa;
using Techninxa.Models;
using Techninxa.Services;

namespace techninxa.Controllers
{
    public class HomeController : Controller
    {
        private readonly ApplicationDbContext dbContext;
        private readonly ManagedUploads uploads;
        private readonly ILogger<HomeController> logger;
        private readonly IWebHostEnvironment environment;

        private readonly IConfiguration Configuration;
        public HomeController(ApplicationDbContext dbContext, IConfiguration configuration, ManagedUploads uploads,
            ILogger<HomeController> logger, IWebHostEnvironment environment)
        {
            this.dbContext = dbContext;
            Configuration = configuration;
            this.uploads = uploads;
            this.logger = logger;
            this.environment = environment;
        }

        // ==============================
        // HOME
        // ==============================
        public async Task<IActionResult> Index()
        {
            // Older Home/Index links should not show IT content at the corporate root.
            if (!string.Equals(Request.Path.Value, "/it-iot-services", StringComparison.OrdinalIgnoreCase))
                return Redirect("/it-iot-services");

            var projects = await dbContext.Projects
                .Where(p => p.Status == "published")
                .OrderByDescending(p => p.CreatedAt)
                .ToListAsync();

            ViewBag.Projects = projects;


            // Load active team members
            var teamMembers = await dbContext.TeamMembers
                .Where(x => x.IsActive)
                .OrderBy(x => x.DisplayOrder)
                .ThenBy(x => x.Id)
                .ToListAsync();

            ViewBag.TeamMembers = teamMembers;


            return View(new ContactMessage());
        }

        [HttpGet("/team/{id:int}/portfolio")]
        public async Task<IActionResult> MemberPortfolio([FromRoute] int id, CancellationToken ct)
        {
            var member = await dbContext.TeamMembers.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == id && item.IsActive, ct);
            if (member is null)
                return NotFound();

            if (!TeamPortfolios.TryNormalize(member.PortfolioUrl, out var url) || url is null)
                return View(member);

            if (!TeamPortfolios.LocalViews.TryGetValue(url, out var view))
                return Redirect(url);

            var portrait = ItIotMedia.PortraitFor(member, environment.WebRootFileProvider);
            ViewBag.MemberName = member.Name;
            ViewBag.MemberRole = member.Role;
            ViewBag.MemberImage = portrait.Url;
            ViewBag.MemberImageAlt = portrait.Alt;
            return View(view);
        }

        // ==============================
        // MAKE A SCHEDULE
        // ==============================
        [Route("/makeschedule")]
        [HttpGet]
        public async Task<IActionResult> MakeASchedule()
        {
            var holidays = await dbContext.HolidaySettings
                .Where(x => x.IsHoliday)
                .Select(x => x.Day)
                .ToListAsync();

            ViewBag.Holidays = holidays;

            return View();
        }

        [Route("/ai-arena")]
        [HttpGet]
        public async Task<IActionResult> Arena()
        {

            return View();
        }
        [Route("/ashik")]
        [HttpGet]
        public async Task<IActionResult> Ashik()
        {

            return View();
        }
        [Route("/murad")]
        [HttpGet]
        public async Task<IActionResult> Murad()
        {

            return View();
        }

        [Route("/durj")]
        [HttpGet]
        public async Task<IActionResult> Durj()
        {

            return View();
        }

        [Route("/tm")]
        [HttpGet]
        public async Task<IActionResult> Tm()
        {

            return View();
        }

        [Route("/em")]
        [HttpGet]
        public async Task<IActionResult> Em()
        {

            return View();
        }

        [Route("/back")]
        [HttpGet]
        public async Task<IActionResult> Backend()
        {

            return View();
        }
        [Route("/nazmul")]
        [HttpGet]
        public async Task<IActionResult> Nazmul()
        {

            return View();
        }



        [Route("/arena-bangla")]
        [HttpGet]
        public async Task<IActionResult> ArenaBangla()
        {

            return View();
        }
        [Route("/labib")]
        [HttpGet]
        public async Task<IActionResult> Labib()
        {
            
            return View();
        }
        [Route("/anik")]
        [HttpGet]
        public async Task<IActionResult> Anik()
        {

            return View();
        }
        [Route("/amrin")]
        [HttpGet]
        public async Task<IActionResult> Amrin()
        {

            return View();
        }
        [Route("/job-portal")]
        [HttpGet]
        public async Task<IActionResult> Job()
        {

            return View();
        }
        [Route("/billal")]
        [HttpGet]
        public async Task<IActionResult> Billal()
        {

            return View();
        }
        [Route("/school-management")]
        [HttpGet]
        public async Task<IActionResult> School()
        {

            return View();
        }
        [Route("/motoservice")]
        [HttpGet]
        public async Task<IActionResult> Motoservice()
        {

            return View();
        }
        [Route("/zenesen")]
        [HttpGet]
        public async Task<IActionResult> Zenesen()
        {

            return View();
        }
        [Route("/acc")]
        [HttpGet]
        public async Task<IActionResult> Acc()
        {

            return View();
        }
        [Route("/jute-portal")]
        [HttpGet]
        public async Task<IActionResult> Jute()
        {

            return View();
        }

        [Route("/mehadi")]
        [HttpGet]
        public async Task<IActionResult> Mehadi()
        {

            return View();
        }
        [Route("/crazydevs")]
        [HttpGet]
        public async Task<IActionResult> Crazydevs()
        {

            return View();
        }
        [Route("/saveit")]
        [HttpGet]
        public async Task<IActionResult> SaveIt()
        {

            return View();
        }
        [Route("/wargaku")]
        [HttpGet]
        public async Task<IActionResult> Wargaku()
        {

            return View();
        }
        [Route("/rasakita")]
        [HttpGet]
        public async Task<IActionResult> Rasakita()
        {

            return View();
        }
        // ==============================
        // GET AVAILABLE TIME SLOTS
        // ==============================
        [Route("/makeschedule/slots")]
        [HttpGet]
        public async Task<IActionResult> GetScheduleSlots(DateTime date)
        {
            date = date.Date;

            // ==============================
            // PAST DATE CHECK
            // ==============================
            if (date < DateTime.Today)
            {
                return Json(new
                {
                    success = false,
                    message = "You cannot select a past date.",
                    slots = new object[] { }
                });
            }

            // ==============================
            // HOLIDAY CHECK
            // ==============================
            var weekday = (Weekday)(((int)date.DayOfWeek + 1) % 7);

            var holiday = await dbContext.HolidaySettings
                .FirstOrDefaultAsync(x => x.Day == weekday);

            if (holiday != null && holiday.IsHoliday)
            {
                return Json(new
                {
                    success = false,
                    holiday = true,
                    message = "This day is unavailable.",
                    slots = new object[] { }
                });
            }

            // ==============================
            // GET ACTIVE TIME SLOTS
            // ==============================
            var timeSlots = await dbContext.TimeSlots
                .Where(x => x.IsActive)
                .OrderBy(x => x.StartTime)
                .ToListAsync();

            // ==============================
            // GET BOOKED SLOTS
            // ==============================
            var bookedSlots = await dbContext.Meetings
                .Where(x =>
                    x.MeetingDate == date &&
                    !x.IsCancelled)
                .Select(x => new
                {
                    x.StartTime,
                    x.EndTime
                })
                .ToListAsync();

            // ==============================
            // REMOVE BOOKED SLOTS
            // ==============================
            var availableSlots = timeSlots
                .Where(slot =>
                    (date != DateTime.Today || slot.StartTime > DateTime.Now.TimeOfDay) &&
                    !bookedSlots.Any(booked =>
                        booked.StartTime < slot.EndTime &&
                        booked.EndTime > slot.StartTime))
                .Select(slot => new
                {
                    id = slot.Id,

                    startTime = slot.StartTime
                        .ToString(@"hh\:mm"),

                    endTime = slot.EndTime
                        .ToString(@"hh\:mm"),

                    displayStart = DateTime.Today
                        .Add(slot.StartTime)
                        .ToString("h:mm tt"),

                    displayEnd = DateTime.Today
                        .Add(slot.EndTime)
                        .ToString("h:mm tt")
                })
                .ToList();

            return Json(new
            {
                success = true,
                holiday = false,
                date = date.ToString("yyyy-MM-dd"),
                slots = availableSlots
            });
        }
        // ==============================
        // BOOK MEETING
        // ==============================
        [Route("/makeschedule/book")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("public-write")]
        public async Task<IActionResult> BookMeeting(
            string name,
            string email,
            string? projectType,
            string? message,
            DateTime meetingDate,
            TimeSpan startTime,
            TimeSpan endTime)
        {
            // ==============================
            // BASIC VALIDATION
            // ==============================
            if (!ModelState.IsValid || string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100 || projectType?.Length > 50 || message?.Length > 1000)
            {
                return Json(new
                {
                    success = false,
                    message = "Please enter your name."
                });
            }

            if (string.IsNullOrWhiteSpace(email) || email.Trim().Length > 150 || !new EmailAddressAttribute().IsValid(email.Trim()))
            {
                return Json(new
                {
                    success = false,
                    message = "Please enter your email."
                });
            }

            if (meetingDate.Date < DateTime.Today)
            {
                return Json(new
                {
                    success = false,
                    message = "You cannot book a past date."
                });
            }

            if (startTime < TimeSpan.Zero || endTime >= TimeSpan.FromDays(1) || startTime >= endTime || (meetingDate.Date == DateTime.Today && startTime <= DateTime.Now.TimeOfDay))
            {
                return Json(new
                {
                    success = false,
                    message = "Invalid time slot."
                });
            }

            meetingDate = meetingDate.Date;
            await using var bookingTransaction = await dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);

            // ==============================
            // CHECK HOLIDAY AGAIN
            // ==============================
            var weekday = (Weekday)(((int)meetingDate.DayOfWeek + 1) % 7);

            var holiday = await dbContext.HolidaySettings
                .FirstOrDefaultAsync(x => x.Day == weekday);

            if (holiday != null && holiday.IsHoliday)
            {
                return Json(new
                {
                    success = false,
                    message = "This date is unavailable."
                });
            }

            // ==============================
            // CHECK TIME SLOT
            // ==============================
            var timeSlot = await dbContext.TimeSlots
                .FirstOrDefaultAsync(x =>
                    x.StartTime == startTime &&
                    x.EndTime == endTime &&
                    x.IsActive);

            if (timeSlot == null)
            {
                return Json(new
                {
                    success = false,
                    message = "This time slot is no longer available."
                });
            }

            // ==============================
            // CHECK IF ALREADY BOOKED
            // ==============================
            var alreadyBooked = await dbContext.Meetings
                .AnyAsync(x =>
                    x.MeetingDate == meetingDate &&
                    x.StartTime < endTime &&
                    x.EndTime > startTime &&
                    !x.IsCancelled);

            if (alreadyBooked)
            {
                return Json(new
                {
                    success = false,
                    message = "Sorry, this time slot has already been booked."
                });
            }

            // ==============================
            // CREATE MEETING
            // ==============================
            var meeting = new Meeting
            {
                Name = name.Trim(),

                Email = email.Trim(),

                ProjectType = string.IsNullOrWhiteSpace(projectType)
                    ? null
                    : projectType.Trim(),

                Message = string.IsNullOrWhiteSpace(message)
                    ? null
                    : message.Trim(),

                MeetingDate = meetingDate,

                StartTime = startTime,

                EndTime = endTime,

                CreatedAt = DateTime.Now,

                IsRead = false,

                IsCancelled = false
            };

            dbContext.Meetings.Add(meeting);

            try
            {
                await dbContext.SaveChangesAsync();
                await bookingTransaction.CommitAsync();
            }
            catch (DbUpdateException)
            {
                return Json(new { success = false, message = "Unable to reserve this slot. Please refresh availability and try again." });
            }

            // ==============================
            // SUCCESS RESPONSE
            // ==============================
            return Json(new
            {
                success = true,

                message = "Your meeting has been scheduled successfully.",

                meeting = new
                {
                    id = meeting.Id,

                    name = meeting.Name,

                    date = meeting.MeetingDate
                        .ToString("dddd, MMMM d, yyyy"),

                    startTime = DateTime.Today
                        .Add(meeting.StartTime)
                        .ToString("h:mm tt"),

                    endTime = DateTime.Today
                        .Add(meeting.EndTime)
                        .ToString("h:mm tt")
                }
            });
        }

        [HttpGet("/InsertProject")]
        public async Task<IActionResult> AddProjects()
        {
            if (HttpContext.Session.GetString("AdminLoggedIn") != "true")
                return RedirectToAction(nameof(AdminAccess));

            return await ShowAddProjectAsync(new ProjectCreateViewModel());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(ManagedUploads.MaxProjectRequestBytes)]
        public async Task<IActionResult> AddProject(ProjectCreateViewModel model)
        {
            if (HttpContext.Session.GetString("AdminLoggedIn") != "true")
                return RedirectToAction(nameof(AdminAccess));

            var hero = model.HeroImage;
            if (hero is null)
                ModelState.AddModelError(nameof(model.HeroImage), "Choose a project cover.");
            else if (ManagedUploads.ImageError(hero) is { } heroError)
                ModelState.AddModelError(nameof(model.HeroImage), heroError);

            foreach (var image in model.Images)
            {
                if (ManagedUploads.ImageError(image) is { } error)
                    ModelState.AddModelError(nameof(model.Images), $"{Path.GetFileName(image.FileName)}: {error}");
            }

            foreach (var video in model.Videos)
            {
                if (video.Length is 0 or > ManagedUploads.MaxVideoBytes ||
                    video.ContentType.ToLowerInvariant() is not ("video/mp4" or "video/webm" or "video/quicktime"))
                    ModelState.AddModelError(nameof(model.Videos), "Choose MP4, WEBM or MOV videos of 50 MB or less.");
            }

            var technologies = model.Technologies
                .Where(item => !string.IsNullOrWhiteSpace(item)).Select(item => item.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (technologies.Any(item => item.Length > 100))
                ModelState.AddModelError(nameof(model.Technologies), "Technology names must be 100 characters or fewer.");
            if (model.FeatureTitles.Any(item => item?.Trim().Length > 150))
                ModelState.AddModelError(nameof(model.FeatureTitles), "Feature titles must be 150 characters or fewer.");

            ValidateProjectUrl(model.ProjectUrl);
            await ValidateNextProjectAsync(model.NextProject);

            if (!ModelState.IsValid || hero is null)
                return await ShowAddProjectAsync(model);

            var project = new Project
            {
                Title = model.Title.Trim(),
                Category = model.Category.Trim(),
                Client = model.Client?.Trim(),
                Year = model.Year,
                ProjectUrl = model.ProjectUrl?.Trim(),
                ShortDescription = model.ShortDescription?.Trim(),
                Overview = model.Overview?.Trim(),
                Status = model.Status == "published" ? "published" : "draft",
                PublishedAt = model.Status == "published" ? DateTime.UtcNow : null,
                NextProjectId = model.NextProject
            };
            var files = new List<string>();
            try
            {
                await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable);
                project.Slug = await AvailableProjectSlugAsync(model.Slug ?? model.Title);
                dbContext.Projects.Add(project);
                await dbContext.SaveChangesAsync();

                var folder = $"projects/{project.Id}";
                project.HeroImage = await uploads.SaveAsync(hero, folder);
                files.Add(project.HeroImage);
                await AddProjectMediaAsync(project, model.Images, "image", folder, files);
                await AddProjectMediaAsync(project, model.Videos, "video", folder, files);

                for (var i = 0; i < technologies.Length; i++)
                    project.Technologies.Add(new ProjectTechnology { Name = technologies[i], DisplayOrder = i });

                for (var i = 0; i < model.FeatureTitles.Count; i++)
                {
                    if (model.FeatureTitles[i]?.Trim() is { Length: > 0 } title)
                    {
                        project.Features.Add(new ProjectFeature
                        {
                            Title = title,
                            Description = model.FeatureDescriptions.ElementAtOrDefault(i)?.Trim(),
                            DisplayOrder = i
                        });
                    }
                }

                await dbContext.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DbUpdateException or DbException)
            {
                foreach (var file in files)
                    uploads.DeleteFile(file);
                logger.LogError(ex, "Could not create a portfolio project.");
                ModelState.AddModelError(string.Empty, "The project could not be saved. Check your files and try again.");
                return await ShowAddProjectAsync(model);
            }

            TempData["ProjectSuccess"] = project.Status == "published"
                ? "Project published successfully."
                : "Project saved as a draft.";
            return RedirectToAction(nameof(AddProjects));
        }

        private async Task AddProjectMediaAsync(Project project, List<IFormFile> media, string type, string folder, List<string> files)
        {
            for (var i = 0; i < media.Count; i++)
            {
                var file = media[i];
                var path = await uploads.SaveAsync(file, folder);
                files.Add(path);
                var originalName = Path.GetFileName(file.FileName);
                project.Media.Add(new ProjectMedia
                {
                    MediaType = type,
                    FilePath = path,
                    OriginalFileName = originalName.Length > 255 ? originalName[..255] : originalName,
                    ContentType = file.ContentType,
                    FileSize = file.Length,
                    DisplayOrder = i
                });
            }
        }

        private async Task<IActionResult> ShowAddProjectAsync(ProjectCreateViewModel model)
        {
            await SetNextProjectsAsync(null, model.NextProject);
            return View("AddProjects", model);
        }

        private async Task SetNextProjectsAsync(int? projectId, int? selectedId)
        {
            var options = await dbContext.Projects.AsNoTracking()
                .Where(item => item.Id != projectId).OrderBy(item => item.Title)
                .Select(item => new { item.Id, item.Title }).ToListAsync();
            ViewData["NextProjects"] = new SelectList(options, "Id", "Title", selectedId);
        }

        private async Task ValidateNextProjectAsync(int? nextId, int? currentId = null)
        {
            if (nextId.HasValue && (nextId == currentId || !await dbContext.Projects.AnyAsync(item => item.Id == nextId.Value)))
                ModelState.AddModelError(string.Empty, "Choose an existing project as the next project.");
        }

        private void ValidateProjectUrl(string? value)
        {
            if (!string.IsNullOrWhiteSpace(value) &&
                (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) ||
                 uri.Scheme is not ("http" or "https") || string.IsNullOrEmpty(uri.Host)))
                ModelState.AddModelError(nameof(Project.ProjectUrl), "Enter a website URL beginning with https:// or http://.");
        }

        private async Task<string> AvailableProjectSlugAsync(string text, int? projectId = null)
        {
            var baseSlug = GenerateSlug(text);
            var slug = baseSlug;
            for (var i = 1; await dbContext.Projects.AnyAsync(item => item.Id != projectId && item.Slug == slug); i++)
            {
                var suffix = $"-{i}";
                slug = baseSlug[..Math.Min(baseSlug.Length, 200 - suffix.Length)] + suffix;
            }
            return slug;
        }

        // ==============================
        // PROJECTS - PUBLIC
        // ==============================
        [Route("/Projects")]
        public async Task<IActionResult> Projects()
        {
            var projects = await dbContext.Projects
                .Where(p => p.Status == "published")
                .OrderByDescending(p => p.CreatedAt)
                .ToListAsync();

            return View(projects);
        }

        // ==============================
        // PROJECT DETAILS - PUBLIC
        // ==============================
        [Route("/Projects/Details/{slug}")]
        public async Task<IActionResult> ProjectDetails(string slug)
        {
            if (string.IsNullOrWhiteSpace(slug))
            {
                return NotFound();
            }

            var project = await dbContext.Projects
                .Include(p => p.Media)
                .Include(p => p.Technologies)
                .Include(p => p.Features)
                .Include(p => p.NextProject)
                .FirstOrDefaultAsync(p =>
                    p.Slug == slug &&
                    p.Status == "published");

            if (project == null)
            {
                return NotFound();
            }

            // Organize media
            project.Media = project.Media
                .OrderBy(m => m.MediaType == "image" ? 0 : 1)
                .ThenBy(m => m.DisplayOrder)
                .ToList();

            // Organize technologies
            project.Technologies = project.Technologies
                .OrderBy(t => t.DisplayOrder)
                .ToList();

            // Organize features
            project.Features = project.Features
                .OrderBy(f => f.DisplayOrder)
                .ToList();

            // Only show next project if it is published
            if (project.NextProject != null &&
                project.NextProject.Status != "published")
            {
                project.NextProject = null;
            }

            return View("ProjectDetails", project);
        }


        // ==============================
        // ADMIN LOGIN PAGE
        // ==============================
        [HttpGet("/AdminAccess")]
        [ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult AdminAccess()
        {
            return HttpContext.Session.GetString("AdminLoggedIn") == "true"
                ? RedirectToAction("Dashboard")
                : View(new LoginViewModel());
        }

        // ==============================
        // ADMIN DASHBOARD - PROTECTED
        // ==============================
        [Route("/Dashboard")]
        public async Task<IActionResult> DashboardAsync()
        {
            // Check if admin is logged in
            if (HttpContext.Session.GetString("AdminLoggedIn") != "true")
            {
                return RedirectToAction("AdminAccess");
            }
            var unreadMeetings = await dbContext.Meetings
    .Where(x => !x.IsRead && !x.IsCancelled)
    .OrderByDescending(x => x.MeetingDate)
    .ThenBy(x => x.StartTime)
    .ToListAsync();

            return View(unreadMeetings);
        }
        [Route("/meetingstojoin")]
        [HttpGet]
        public async Task<IActionResult> MeetingstojoinAsync()
        {
            // Check if admin is logged in
            if (HttpContext.Session.GetString("AdminLoggedIn") != "true")
            {
                return RedirectToAction("AdminAccess");
            }
            var meetings = await dbContext.Meetings
      .Where(x => !x.IsCancelled)
      .OrderByDescending(x => x.MeetingDate)
      .ThenBy(x => x.StartTime)
      .ToListAsync();
            return View(meetings);
        }
        [Route("/clientsmesseges")]
        [HttpGet]
        public async Task<IActionResult> ClientMesseges()
        {
            // Check if admin is logged in
            if (HttpContext.Session.GetString("AdminLoggedIn") != "true")
            {
                return RedirectToAction("AdminAccess");
            }
            var msg = await dbContext.ContactMessages.ToListAsync();
            return View(msg);
        }
        [HttpGet("/Project/Edit/{id:int}")]
        public async Task<IActionResult> EditProject([FromRoute] int id)
        {
            if (HttpContext.Session.GetString("AdminLoggedIn") != "true")
                return RedirectToAction(nameof(AdminAccess));

            var project = await dbContext.Projects.FindAsync(id);
            if (project is null)
                return NotFound();

            return await ShowEditProjectAsync(project);
        }

        [HttpPost("/Project/Delete/{id:int}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteProject([FromRoute] int id)
        {
            if (HttpContext.Session.GetString("AdminLoggedIn") != "true")
                return RedirectToAction(nameof(AdminAccess));

            var project = await dbContext.Projects
                .Include(item => item.Media).Include(item => item.Technologies).Include(item => item.Features)
                .AsSplitQuery().FirstOrDefaultAsync(item => item.Id == id);
            if (project is null)
                return NotFound();

            var referencingProjects = await dbContext.Projects.Where(item => item.NextProjectId == id).ToListAsync();
            foreach (var item in referencingProjects)
                item.NextProjectId = null;

            dbContext.ProjectMedia.RemoveRange(project.Media);
            dbContext.ProjectTechnologies.RemoveRange(project.Technologies);
            dbContext.ProjectFeatures.RemoveRange(project.Features);
            dbContext.Projects.Remove(project);
            await dbContext.SaveChangesAsync();

            uploads.DeleteProjectFolder(id);
            TempData["ProjectSuccess"] = "Project deleted successfully.";
            return RedirectToAction(nameof(ProjectList));
        }

        [HttpPost("/Project/Edit/{id:int}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditProject(
            [FromRoute] int id,
            [Bind("Id,Title,Category,Client,Year,ProjectUrl,ShortDescription,Overview,Slug,Status,NextProjectId")] Project model,
            IFormFile? HeroImage)
        {
            if (HttpContext.Session.GetString("AdminLoggedIn") != "true")
                return RedirectToAction(nameof(AdminAccess));

            if (id != model.Id)
                return BadRequest();

            var project = await dbContext.Projects.FindAsync(id);
            if (project is null)
                return NotFound();

            if (string.IsNullOrWhiteSpace(model.Slug))
                ModelState.Remove(nameof(Project.Slug));
            if (!string.Equals(project.ProjectUrl, model.ProjectUrl, StringComparison.Ordinal))
                ValidateProjectUrl(model.ProjectUrl);

            var nextProjectId = Request.Form.ContainsKey(nameof(Project.NextProjectId)) ? model.NextProjectId : project.NextProjectId;
            if (nextProjectId != project.NextProjectId)
                await ValidateNextProjectAsync(nextProjectId, id);
            if (HeroImage is not null && ManagedUploads.ImageError(HeroImage) is { } error)
                ModelState.AddModelError(nameof(HeroImage), error);

            if (!ModelState.IsValid)
                return await ShowEditProjectAsync(project);

            string? newImage = null;
            try
            {
                await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable);
                if (HeroImage is not null)
                {
                    newImage = await uploads.SaveAsync(HeroImage, $"projects/{id}");
                    project.HeroImage = newImage;
                }

                project.Title = model.Title.Trim();
                project.Category = model.Category.Trim();
                project.Client = model.Client?.Trim();
                project.Year = model.Year;
                project.ProjectUrl = model.ProjectUrl?.Trim();
                project.ShortDescription = model.ShortDescription?.Trim();
                project.Overview = model.Overview?.Trim();
                project.NextProjectId = nextProjectId;
                if (!string.Equals(model.Slug, project.Slug, StringComparison.Ordinal))
                    project.Slug = await AvailableProjectSlugAsync(string.IsNullOrWhiteSpace(model.Slug) ? model.Title : model.Slug, id);
                project.Status = model.Status == "published" ? "published" : "draft";
                project.PublishedAt = project.Status == "published" ? project.PublishedAt ?? DateTime.UtcNow : null;
                project.UpdatedAt = DateTime.UtcNow;

                await dbContext.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DbUpdateException or DbException)
            {
                uploads.DeleteFile(newImage);
                logger.LogError(ex, "Could not update portfolio project {ProjectId}.", id);
                await dbContext.Entry(project).ReloadAsync();
                ModelState.AddModelError(string.Empty, "The project could not be updated. Check your changes and try again.");
                return await ShowEditProjectAsync(project);
            }

            TempData["ProjectSuccess"] = "Project updated successfully.";
            return RedirectToAction(nameof(ProjectList));
        }

        private async Task<IActionResult> ShowEditProjectAsync(Project project)
        {
            await SetNextProjectsAsync(project.Id, project.NextProjectId);
            return View("EditProject", project);
        }

        [Route("/ProjectList")]
        [HttpGet]
        public async Task<IActionResult> ProjectList()
        {
            // ==============================
            // CHECK ADMIN LOGIN
            // ==============================
            if (HttpContext.Session.GetString("AdminLoggedIn") != "true")
            {
                return RedirectToAction("AdminAccess");
            }

            // ==============================
            // LOAD PROJECTS WITH RELATED DATA
            // ==============================
            var projects = await dbContext.Projects
                .Include(x => x.Media)
                .Include(x => x.Technologies)
                .Include(x => x.Features)
                .Include(x => x.NextProject)
                .OrderByDescending(x => x.CreatedAt)
                .ToListAsync();

            return View(projects);
        }
        [Route("/timeslots")]
        [HttpGet]
        public async Task<IActionResult> SetTimeSlots()
        {
            // Check admin login
            if (HttpContext.Session.GetString("AdminLoggedIn") != "true")
            {
                return RedirectToAction("AdminAccess");
            }
            var timeSlots = await dbContext.TimeSlots
               .OrderBy(x => x.StartTime)
               .ToListAsync();

            return View(timeSlots);

        }
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Add(
           TimeSpan startTime,
           TimeSpan endTime)
        {
            if (HttpContext.Session.GetString("AdminLoggedIn") != "true") return Unauthorized();
            if (!ModelState.IsValid || startTime < TimeSpan.Zero || endTime >= TimeSpan.FromDays(1) || startTime >= endTime)
            {
                TempData["TimeSlotError"] =
                    "End time must be later than start time.";

                return RedirectToAction(nameof(SetTimeSlots));
            }

            var exists = await dbContext.TimeSlots
                .AnyAsync(x =>
                    x.StartTime == startTime &&
                    x.EndTime == endTime);

            if (exists)
            {
                TempData["TimeSlotError"] =
                    "This time slot already exists.";

                return RedirectToAction(nameof(SetTimeSlots));
            }

            var timeSlot = new TimeSlot
            {
                StartTime = startTime,
                EndTime = endTime,
                IsActive = true,
                CreatedAt = DateTime.Now
            };

            dbContext.TimeSlots.Add(timeSlot);

            await dbContext.SaveChangesAsync();

            TempData["TimeSlotSuccess"] =
                "Time slot added successfully.";

            return RedirectToAction(nameof(SetTimeSlots));
        }


        // ==============================
        // DELETE
        // ==============================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            if (HttpContext.Session.GetString("AdminLoggedIn") != "true") return Unauthorized();
            var timeSlot = await dbContext.TimeSlots
                .FindAsync(id);

            if (timeSlot == null)
            {
                return NotFound();
            }

            dbContext.TimeSlots.Remove(timeSlot);

            await dbContext.SaveChangesAsync();

            TempData["TimeSlotSuccess"] =
                "Time slot deleted successfully.";

            return RedirectToAction(nameof(SetTimeSlots));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Toggle(int id)
        {
            if (HttpContext.Session.GetString("AdminLoggedIn") != "true") return Unauthorized();
            var timeSlot = await dbContext.TimeSlots
                .FindAsync(id);

            if (timeSlot == null)
            {
                return NotFound();
            }

            timeSlot.IsActive = !timeSlot.IsActive;

            await dbContext.SaveChangesAsync();

            return RedirectToAction(nameof(SetTimeSlots));
        }

        // ==============================
        // SET HOLIDAYS
        // ==============================
        [Route("/setholydays")]
        [HttpGet]
        public async Task<IActionResult> Setholydays()
        {
            // Check admin login
            if (HttpContext.Session.GetString("AdminLoggedIn") != "true")
            {
                return RedirectToAction("AdminAccess");
            }

            var existingSettings = await dbContext.HolidaySettings
                .ToListAsync();

            var model = Enum.GetValues<Weekday>()
                .Select(day => new HolidayDayViewModel
                {
                    Day = day,
                    IsHoliday = existingSettings
                        .Any(x => x.Day == day && x.IsHoliday)
                })
                .ToList();

            return View(model);
        }
        // ==============================
        // COMPANY CHAT
        // ==============================

        [Route("/CompanyChat")]
        [HttpGet]
        public IActionResult CompanyChat()
        {
            if (User.Identity?.IsAuthenticated != true)
            {
                return View("CompanyChatLogin");
            }

            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("login")]
        public async Task<IActionResult> CompanyChatLogin(
    Techninxa.Models.CompanyChatLoginViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View("CompanyChatLogin", model);
            }

            var companyUsername =
                Configuration["CompanyChat:Username"];

            var companyPassword =
                Configuration["CompanyChat:Password"];

            // Validate shared company credentials
            if (!string.IsNullOrWhiteSpace(companyUsername) && !string.IsNullOrWhiteSpace(companyPassword) &&
                model.Username == companyUsername &&
                model.Password == companyPassword)
            {
                // Make sure employee name is not empty
                if (string.IsNullOrWhiteSpace(model.DisplayName))
                {
                    ModelState.AddModelError(
                        "DisplayName",
                        "Please enter your name.");

                    return View("CompanyChatLogin", model);
                }

                // User successfully entered the company chat
                await HttpContext.SignInAsync("CompanyChat", new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, model.DisplayName.Trim()) }, "CompanyChat")));
                HttpContext.Session.SetString(
                    "CompanyChatLoggedIn",
                    "true");

                // IMPORTANT:
                // Store the employee's individual name,
                // NOT the shared company username.
                HttpContext.Session.SetString(
                    "CompanyChatUsername",
                    model.DisplayName.Trim());

                return RedirectToAction("CompanyChat");
            }

            ModelState.AddModelError(
                "",
                "Invalid company username or password.");

            return View("CompanyChatLogin", model);
        }


        [HttpPost]
        [ValidateAntiForgeryToken]
        [Route("/CompanyChat/Logout")]
        public async Task<IActionResult> CompanyChatLogout()
        {
            await HttpContext.SignOutAsync("CompanyChat");
            HttpContext.Session.Remove("CompanyChatLoggedIn");
            HttpContext.Session.Remove("CompanyChatUsername");

            return RedirectToAction("CompanyChat");
        }

        [HttpGet]
        [Route("/CompanyChat/Messages")]
        public async Task<IActionResult> CompanyChatMessages()
        {
            if (User.Identity?.IsAuthenticated != true)
            {
                return Unauthorized();
            }

            var messages = await dbContext.ChatMessages
                .OrderByDescending(x => x.SentAt)
                .Take(200)
                .OrderBy(x => x.SentAt)
                .Select(x => new
                {
                    id = x.Id,
                    username = x.Username,
                    message = x.Message,
                    sentAt = x.SentAt.ToString("hh:mm tt")
                })
                .ToListAsync();

            return Json(messages);
        }

        // ==============================
        // SAVE HOLIDAYS
        // ==============================
        [HttpPost]
        [Route("/setholydays")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Setholydays(
            List<HolidayDayViewModel> model)
        {
            // Check admin login
            if (HttpContext.Session.GetString("AdminLoggedIn") != "true")
            {
                return RedirectToAction("AdminAccess");
            }

            if (!ModelState.IsValid || model.Count == 0 || model.Select(item => item.Day).Distinct().Count() != model.Count)
            {
                TempData["HolidayError"] = "Choose valid weekdays and try again.";
                return RedirectToAction("Setholydays");
            }

            // Get existing settings
            var existingSettings = await dbContext.HolidaySettings
                .ToListAsync();

            // Update existing records
            foreach (var item in model)
            {
                var setting = existingSettings
                    .FirstOrDefault(x => x.Day == item.Day);

                if (setting != null)
                {
                    setting.IsHoliday = item.IsHoliday;
                }
                else
                {
                    dbContext.HolidaySettings.Add(new HolidaySetting
                    {
                        Day = item.Day,
                        IsHoliday = item.IsHoliday
                    });
                }
            }

            await dbContext.SaveChangesAsync();

            TempData["HolidaySuccess"] =
                "Holiday schedule saved successfully!";

            return RedirectToAction("Setholydays");
        }
        // ==============================
        // LOGIN
        // ==============================
        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("login")]
        public async Task<IActionResult> Login(LoginViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View("AdminAccess", model);
            }

            var user = await dbContext.User
                .FirstOrDefaultAsync(x => x.Username == model.Username.Trim());

            // Invalid login
            if (user == null || !Techninxa.Services.AdminCredentials.Verify(user, model.Password))
            {
                ModelState.AddModelError(string.Empty, "The admin username or password is incorrect.");
                return View("AdminAccess", model);
            }

            // ==============================
            // LOGIN SUCCESS
            // ==============================
            HttpContext.Session.SetString("AdminLoggedIn", "true");
            HttpContext.Session.SetString("AdminUsername", user.Username);

            // Send user to protected page
            return RedirectToAction("Dashboard");
        }


        // ==============================
        // LOGOUT
        // ==============================
        [Route("/AdminLogout")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult AdminLogout()
        {
            HttpContext.Session.Clear();

            return RedirectToAction("AdminAccess");
        }


        // ==============================
        // CONTACT MESSAGE
        // ==============================
        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("public-write")]
        public async Task<IActionResult> SubmitMessege(ContactMessage model)
        {
            if (!ModelState.IsValid)
            {
                TempData["ContactError"] = "Please check your contact details and try again.";
                return Redirect("/it-iot-services#contact");
            }

            model.Id = 0;
            model.CreatedAt = DateTime.UtcNow;

            dbContext.ContactMessages.Add(model);

            await dbContext.SaveChangesAsync();

            TempData["SuccessMessage"] =
                "Your message has been sent successfully!";

            return RedirectToAction("Index");
        }

        private string GenerateSlug(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return Guid.NewGuid().ToString("N");

            text = text.ToLowerInvariant();

            text = Regex.Replace(
                text,
                @"[^a-z0-9\s-]",
                ""
            );

            text = Regex.Replace(
                text,
                @"\s+",
                "-"
            );

            text = Regex.Replace(
                text,
                @"-+",
                "-"
            );

            var slug = text.Trim('-');
            return slug.Length == 0 ? Guid.NewGuid().ToString("N") : slug;
        }
        // =========================
        // TEAM MEMBERS
        // =========================

        [HttpGet]
        [Route("/Team")]
        public async Task<IActionResult> Team()
        {

            if (HttpContext.Session.GetString("AdminLoggedIn") != "true") return RedirectToAction("AdminAccess");
            var members = await dbContext.TeamMembers
                .OrderBy(x => x.DisplayOrder)
                .ThenBy(x => x.Id)
                .ToListAsync();

            return View(members);
        }


        [HttpGet("/Team/Create")]
        public IActionResult CreateTeam()
        {
            if (HttpContext.Session.GetString("AdminLoggedIn") != "true")
                return RedirectToAction(nameof(AdminAccess));

            return View(new TeamMember());
        }

        [HttpPost("/Team/Create")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateTeam(
            [Bind("Name,Department,Role,AltText,PortfolioUrl,DisplayOrder,IsActive")] TeamMember model,
            IFormFile? ImageFile)
        {
            if (HttpContext.Session.GetString("AdminLoggedIn") != "true")
                return RedirectToAction(nameof(AdminAccess));

            ValidateTeamForm(model, ImageFile);
            if (!ModelState.IsValid)
                return View(model);

            var member = new TeamMember();
            SetTeamFields(member, model);
            dbContext.TeamMembers.Add(member);
            if (!await SaveTeamAsync(member, ImageFile))
                return View(model);

            TempData["TeamSuccess"] = "Team member added successfully.";
            return RedirectToAction(nameof(Team));
        }

        [HttpGet("/Team/Edit/{id:int}")]
        public async Task<IActionResult> EditTeam([FromRoute] int id)
        {
            if (HttpContext.Session.GetString("AdminLoggedIn") != "true")
                return RedirectToAction(nameof(AdminAccess));

            var member = await dbContext.TeamMembers.FindAsync(id);
            return member is null ? NotFound() : View(member);
        }

        [HttpPost("/Team/Edit/{id:int}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditTeam(
            [FromRoute] int id,
            [Bind("Id,Name,Department,Role,AltText,PortfolioUrl,DisplayOrder,IsActive")] TeamMember model,
            IFormFile? ImageFile)
        {
            if (HttpContext.Session.GetString("AdminLoggedIn") != "true")
                return RedirectToAction(nameof(AdminAccess));

            if (id != model.Id)
                return BadRequest();

            var member = await dbContext.TeamMembers.FindAsync(id);
            if (member is null)
                return NotFound();

            var previousImage = member.Image;
            model.Image = previousImage;
            if (!Request.Form.ContainsKey(nameof(TeamMember.PortfolioUrl)))
                model.PortfolioUrl = member.PortfolioUrl;
            ValidateTeamForm(model, ImageFile);
            if (!ModelState.IsValid)
                return View(model);

            SetTeamFields(member, model);
            if (!await SaveTeamAsync(member, ImageFile))
                return View(model);

            if (ImageFile is not null)
                await DeleteUnusedTeamImageAsync(previousImage);

            TempData["TeamSuccess"] = "Team member updated successfully.";
            return RedirectToAction(nameof(Team));
        }

        [HttpPost("/Team/Delete/{id:int}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteTeam([FromRoute] int id)
        {
            if (HttpContext.Session.GetString("AdminLoggedIn") != "true")
                return RedirectToAction(nameof(AdminAccess));

            var member = await dbContext.TeamMembers.FindAsync(id);
            if (member is null)
                return NotFound();

            dbContext.TeamMembers.Remove(member);
            await dbContext.SaveChangesAsync();
            await DeleteUnusedTeamImageAsync(member.Image);

            TempData["TeamSuccess"] = "Team member deleted successfully.";
            return RedirectToAction(nameof(Team));
        }

        private void ValidateTeamForm(TeamMember model, IFormFile? image)
        {
            if (image is not null && ManagedUploads.ImageError(image) is { } error)
                ModelState.AddModelError("ImageFile", error);
            if (TeamPortfolios.TryNormalize(model.PortfolioUrl, out var link))
                model.PortfolioUrl = link;
            else
                ModelState.AddModelError(nameof(model.PortfolioUrl), "Enter a listed Cytech portfolio path or an external HTTPS portfolio link.");
        }

        private static void SetTeamFields(TeamMember member, TeamMember form)
        {
            member.Name = form.Name.Trim();
            member.Department = form.Department.Trim();
            member.Role = form.Role.Trim();
            member.AltText = form.AltText?.Trim();
            member.PortfolioUrl = form.PortfolioUrl;
            member.DisplayOrder = form.DisplayOrder;
            member.IsActive = form.IsActive;
        }

        private async Task<bool> SaveTeamAsync(TeamMember member, IFormFile? photo)
        {
            string? newImage = null;
            try
            {
                if (photo is not null)
                {
                    newImage = await uploads.SaveAsync(photo, "teams");
                    member.Image = newImage;
                }
                await dbContext.SaveChangesAsync();
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DbUpdateException)
            {
                uploads.DeleteFile(newImage);
                logger.LogError(ex, "Could not save team member {MemberId}.", member.Id);
                ModelState.AddModelError(string.Empty, "The team member could not be saved. Check the details and try again.");
                return false;
            }
        }

        private async Task DeleteUnusedTeamImageAsync(string? image)
        {
            if (!UploadTypes.IsManagedTeamImage(image))
                return;
            try
            {
                if (!await dbContext.TeamMembers.AnyAsync(member => member.Image == image))
                    uploads.DeleteFile(image);
            }
            catch (DbException ex)
            {
                logger.LogWarning(ex, "Could not check whether a former team photo is still referenced.");
            }
        }

        // =========================
        // ACTIVE / INACTIVE
        // =========================

        [HttpPost]
        [Route("/Team/Toggle/{id:int}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleTeam([FromRoute] int id)
        {
            if (HttpContext.Session.GetString("AdminLoggedIn") != "true")
                return RedirectToAction("AdminAccess");

            var member =
                await dbContext.TeamMembers.FindAsync(id);

            if (member == null)
                return NotFound();

            member.IsActive = !member.IsActive;
            await dbContext.SaveChangesAsync();

            TempData["TeamSuccess"] = member.IsActive ? "Team member is now visible." : "Team member is hidden.";
            return RedirectToAction(nameof(Team));
        }
    }
}
