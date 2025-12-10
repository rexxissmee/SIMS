using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using SIMS.Models;
using SIMS.Services.Interfaces;
using System.Globalization;
using System.IO;
using System.Linq;

namespace SIMS.Controllers
{
    [Authorize]
    public class LecturerController : BaseController
    {
        private readonly ILecturerService _lecturerService;
        private readonly IImportExportService _importExportService;
        private readonly IWebHostEnvironment _env;

        public LecturerController(ILecturerService lecturerService, IImportExportService importExportService, UserManager<User> userManager, IWebHostEnvironment env) : base(userManager)
        {
            _lecturerService = lecturerService;
            _importExportService = importExportService;
            _env = env;
        }

        public async Task<IActionResult> MyCourses()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null || !string.Equals(user.Role, "Lecturer", StringComparison.OrdinalIgnoreCase))
            {
                return Forbid();
            }

            var courseViewModels = await _lecturerService.GetLecturerCoursesAsync(user.Id);
            if (courseViewModels == null)
            {
                return NotFound();
            }

            return View(courseViewModels);
        }

        public async Task<IActionResult> CourseStudents(int courseId)
        {
            try
            {
                var user = await _userManager.GetUserAsync(User);
                if (user == null || !string.Equals(user.Role, "Lecturer", StringComparison.OrdinalIgnoreCase))
                {
                    return Forbid();
                }

                var (course, enrollments) = await _lecturerService.GetCourseStudentsAsync(user.Id, courseId);

                if (course == null || enrollments == null)
                {
                    TempData["Error"] = "Course not found or you don't have permission to view it.";
                    return RedirectToAction("MyCourses");
                }

                // Pagination
                int page = 1;
                int pageSize = 10;
                var queryString = HttpContext.Request.QueryString.ToString();
                if (!string.IsNullOrEmpty(queryString))
                {
                    var pageParam = HttpContext.Request.Query["page"].ToString();
                    if (!string.IsNullOrEmpty(pageParam) && int.TryParse(pageParam, out int p))
                    {
                        page = p;
                    }
                }

                var totalStudents = enrollments.Count;
                var pagedStudents = enrollments.Skip((page - 1) * pageSize).Take(pageSize).ToList();

                ViewBag.Course = course;
                ViewBag.CurrentPage = page;
                ViewBag.TotalPages = (int)Math.Ceiling((double)totalStudents / pageSize);
                ViewBag.PageSize = pageSize;
                ViewBag.Action = "CourseStudents";
                ViewBag.Controller = "Lecturer";
                ViewBag.RouteValues = new Dictionary<string, object> { { "courseId", courseId } };

                return View(pagedStudents);
            }
            catch (Exception ex)
            {
                // Log the exception (you might want to use a proper logging framework)
                TempData["Error"] = $"An error occurred while loading course students: {ex.Message}";
                return RedirectToAction("MyCourses");
            }
        }

        public async Task<IActionResult> ViewProfile()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null)
            {
                return RedirectToAction("Login", "Account");
            }

            var (userProfile, lecturer) = await _lecturerService.GetLecturerProfileAsync(user.Id);

            if (userProfile == null)
            {
                return RedirectToAction("Login", "Account");
            }

            ViewBag.Lecturer = lecturer;
            return View(userProfile);
        }

        [HttpGet]
        public IActionResult DownloadGradeTemplate()
        {
            var templatePath = Path.Combine(_env.ContentRootPath, "docs", "course-grade-import-template.csv");
            if (!System.IO.File.Exists(templatePath))
            {
                return NotFound();
            }

            return PhysicalFile(templatePath, "text/csv", "course-grade-import-template.csv");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ImportCourseGrades(int courseId, IFormFile? gradeFile)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null || !string.Equals(user.Role, "Lecturer", StringComparison.OrdinalIgnoreCase))
            {
                return Forbid();
            }

            if (gradeFile == null)
            {
                TempData["Error"] = "Please select a file to upload.";
                return RedirectToAction("CourseStudents", new { courseId });
            }

            var result = await _importExportService.ImportCourseGradesAsync(courseId, gradeFile, user.Id);

            if (result.Success)
            {
                TempData["Success"] = result.Message;
            }
            else
            {
                TempData["Error"] = result.Message;
            }

            if (result.Errors.Any())
            {
                TempData["GradeErrors"] = string.Join("||", result.Errors);
            }

            return RedirectToAction("CourseStudents", new { courseId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateStudentGrade(int courseId, int studentId, string? grade)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null || !string.Equals(user.Role, "Lecturer", StringComparison.OrdinalIgnoreCase))
            {
                return Json(new { success = false, message = "You are not authorized to update grades." });
            }

            decimal? gradeValue = null;
            if (!string.IsNullOrWhiteSpace(grade))
            {
                if (!(decimal.TryParse(grade, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ||
                      decimal.TryParse(grade, NumberStyles.Float, CultureInfo.CurrentCulture, out parsed)))
                {
                    return Json(new { success = false, message = "Invalid grade format." });
                }

                parsed = Math.Round(parsed, 2, MidpointRounding.AwayFromZero);

                if (parsed < 0 || parsed > 100)
                {
                    return Json(new { success = false, message = "Grade must be between 0 and 100." });
                }

                gradeValue = parsed;
            }

            var result = await _lecturerService.UpdateStudentGradeAsync(user.Id, courseId, studentId, gradeValue);

            return Json(new
            {
                success = result.Success,
                message = result.Message,
                grade = gradeValue?.ToString("0.##") ?? string.Empty
            });
        }
    }
}
