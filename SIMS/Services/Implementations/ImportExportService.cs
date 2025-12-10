using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using OfficeOpenXml;
using CsvHelper;
using CsvHelper.Configuration;
using System.Globalization;
using System;
using SIMS.Data;
using SIMS.Models;
using SIMS.Services.Interfaces;

namespace SIMS.Services.Implementations
{
    public class ImportExportService : IImportExportService
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<User> _userManager;
        private readonly ILogger<ImportExportService> _logger;
        private readonly IMemoryCache _cache;
        private const string USER_STATS_CACHE_KEY = "UserStatistics";

        public ImportExportService(
            ApplicationDbContext context,
            UserManager<User> userManager,
            ILogger<ImportExportService> logger,
            IMemoryCache cache)
        {
            _context = context;
            _userManager = userManager;
            _logger = logger;
            _cache = cache;
        }

        public async Task<ImportResult> ImportUsersAsync(IFormFile file, bool skipDuplicates = true)
        {
            var result = new ImportResult();

            if (file == null || file.Length == 0)
            {
                result.Success = false;
                result.Message = "Please select a file to import.";
                return result;
            }

            var fileExtension = Path.GetExtension(file.FileName).ToLower();
            if (fileExtension != ".csv" && fileExtension != ".xlsx" && fileExtension != ".xls")
            {
                result.Success = false;
                result.Message = "Only CSV and Excel files are supported.";
                return result;
            }

            var users = new List<UserImportModel>();

            try
            {
                if (fileExtension == ".csv")
                {
                    users = await ParseCsvFile(file);
                }
                else
                {
                    users = ParseExcelFile(file);
                }

                if (!users.Any())
                {
                    result.Success = false;
                    result.Message = "No valid data found in the file.";
                    return result;
                }

                _logger.LogInformation($"Parsed {users.Count} users from file");

                var importedCount = 0;
                var skippedCount = 0;

                var requiresStudentMajor = users.Any(u => string.Equals(u.Role, "student", StringComparison.OrdinalIgnoreCase));
                var requiresLecturerDepartment = users.Any(u => string.Equals(u.Role, "lecturer", StringComparison.OrdinalIgnoreCase));

                Major? defaultMajor = null;
                var majorLookup = new Dictionary<string, Major>(StringComparer.OrdinalIgnoreCase);
                if (requiresStudentMajor)
                {
                    var majors = await _context.Majors.AsNoTracking().ToListAsync();
                    if (!majors.Any())
                    {
                        result.Success = false;
                        result.Message = "No majors found in database. Please create at least one major before importing students.";
                        return result;
                    }

                    defaultMajor = majors.First();
                    foreach (var major in majors)
                    {
                        if (!string.IsNullOrWhiteSpace(major.Name))
                        {
                            majorLookup[major.Name.Trim()] = major;
                        }
                    }

                    _logger.LogInformation($"Using default major: {defaultMajor.Name} (ID: {defaultMajor.MajorId})");
                }

                Department? defaultDepartment = null;
                var departmentLookup = new Dictionary<string, Department>(StringComparer.OrdinalIgnoreCase);
                if (requiresLecturerDepartment)
                {
                    var departments = await _context.Departments.AsNoTracking().ToListAsync();
                    if (!departments.Any())
                    {
                        result.Success = false;
                        result.Message = "No departments found in database. Please create at least one department before importing lecturers.";
                        return result;
                    }

                    defaultDepartment = departments.First();
                    foreach (var department in departments)
                    {
                        if (!string.IsNullOrWhiteSpace(department.Name))
                        {
                            departmentLookup[department.Name.Trim()] = department;
                        }
                    }

                    _logger.LogInformation($"Using default department: {defaultDepartment.Name} (ID: {defaultDepartment.DepartmentId})");
                }

                for (int i = 0; i < users.Count; i++)
                {
                    var userData = users[i];
                    var rowNumber = i + 2;

                    try
                    {
                        // Validate required fields
                        if (string.IsNullOrWhiteSpace(userData.Name) ||
                            string.IsNullOrWhiteSpace(userData.Email) ||
                            string.IsNullOrWhiteSpace(userData.Password) ||
                            string.IsNullOrWhiteSpace(userData.Role))
                        {
                            result.Errors.Add($"Row {rowNumber}: Missing required fields (Name, Email, Password, Role)");
                            _logger.LogWarning($"Skipping user {userData.Email}: Missing required fields");
                            continue;
                        }

                        // Check for duplicate email if skipDuplicates is true
                        if (skipDuplicates)
                        {
                            var existingUser = await _userManager.FindByEmailAsync(userData.Email);
                            if (existingUser != null)
                            {
                                skippedCount++;
                                continue;
                            }
                        }

                        // Validate role
                        var validRoles = new[] { "admin", "lecturer", "student" };
                        if (!validRoles.Contains(userData.Role.ToLower()))
                        {
                            result.Errors.Add($"Row {rowNumber}: Invalid role '{userData.Role}'. Must be Admin, Lecturer, or Student");
                            _logger.LogWarning($"Skipping user {userData.Email}: Invalid role '{userData.Role}'");
                            continue;
                        }

                        _logger.LogInformation($"Creating user: {userData.Email} with role {userData.Role}");

                        // Create user
                        var user = new User
                        {
                            UserName = userData.Email,
                            Email = userData.Email,
                            Name = userData.Name,
                            Role = userData.Role,
                            StudentCode = userData.StudentCode,
                            DateOfBirth = userData.DateOfBirth,
                            Phone = userData.Phone,
                            Gender = userData.Gender,
                            Address = userData.Address,
                            EmailConfirmed = true
                        };

                        var createResult = await _userManager.CreateAsync(user, userData.Password);

                        if (createResult.Succeeded)
                        {
                            await _userManager.AddToRoleAsync(user, userData.Role);

                            // Create role-specific records
                            switch (userData.Role.ToLower())
                            {
                                case "student":
                                    var targetMajor = defaultMajor!;
                                    if (!string.IsNullOrWhiteSpace(userData.MajorName))
                                    {
                                        var majorKey = userData.MajorName.Trim();
                                        if (majorLookup.TryGetValue(majorKey, out var matchedMajor))
                                        {
                                            targetMajor = matchedMajor;
                                            _logger.LogInformation($"Matched major '{userData.MajorName}' to ID {targetMajor.MajorId}");
                                        }
                                        else
                                        {
                                            result.Errors.Add($"Row {rowNumber}: Major '{userData.MajorName}' not found. Using default major '{defaultMajor!.Name}'.");
                                            _logger.LogWarning($"Major '{userData.MajorName}' not found. Falling back to default major '{defaultMajor!.Name}' for user {userData.Email}");
                                        }
                                    }

                                    var student = new Student { UserId = user.Id, MajorId = targetMajor.MajorId };
                                    _context.Students.Add(student);
                                    _logger.LogInformation($"Created student record for {userData.Email} in major {targetMajor.Name}");
                                    break;
                                case "lecturer":
                                    var targetDepartment = defaultDepartment!;
                                    if (!string.IsNullOrWhiteSpace(userData.DepartmentName))
                                    {
                                        var departmentKey = userData.DepartmentName.Trim();
                                        if (departmentLookup.TryGetValue(departmentKey, out var matchedDepartment))
                                        {
                                            targetDepartment = matchedDepartment;
                                            _logger.LogInformation($"Matched department '{userData.DepartmentName}' to ID {targetDepartment.DepartmentId}");
                                        }
                                        else
                                        {
                                            result.Errors.Add($"Row {rowNumber}: Department '{userData.DepartmentName}' not found. Using default department '{defaultDepartment!.Name}'.");
                                            _logger.LogWarning($"Department '{userData.DepartmentName}' not found. Falling back to default department '{defaultDepartment!.Name}' for user {userData.Email}");
                                        }
                                    }

                                    var lecturer = new Lecturer { UserId = user.Id, DepartmentId = targetDepartment.DepartmentId };
                                    _context.Lecturers.Add(lecturer);
                                    _logger.LogInformation($"Created lecturer record for {userData.Email} in department {targetDepartment.Name}");
                                    break;
                                case "admin":
                                    var admin = new Admin { UserId = user.Id };
                                    _context.Admins.Add(admin);
                                    _logger.LogInformation($"Created admin record for {userData.Email}");
                                    break;
                            }

                            await _context.SaveChangesAsync();
                            importedCount++;
                            _logger.LogInformation($"Successfully imported user: {userData.Email}");
                        }
                        else
                        {
                            var errorMsg = string.Join(", ", createResult.Errors.Select(e => e.Description));
                            result.Errors.Add($"Row {rowNumber}: {errorMsg}");
                            _logger.LogWarning($"Failed to create user {userData.Email}: {errorMsg}");
                        }
                    }
                    catch (Exception ex)
                    {
                        result.Errors.Add($"Row {rowNumber}: {ex.Message}");
                    }
                }

                await InvalidateUserStatsCache();

                var message = $"Imported {importedCount} users successfully.";
                if (skippedCount > 0)
                {
                    message += $" Skipped {skippedCount} duplicate emails.";
                }

                result.Success = true;
                result.Message = message;
                result.ImportedCount = importedCount;
                result.SkippedCount = skippedCount;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error importing users");
                result.Success = false;
                result.Message = "Error processing file: " + ex.Message;
            }

            return result;
        }

        public async Task<ImportResult> ImportCourseGradesAsync(int courseId, IFormFile file, string lecturerUserId)
        {
            var result = new ImportResult();

            if (file == null || file.Length == 0)
            {
                result.Success = false;
                result.Message = "Please select a CSV or Excel file to import.";
                return result;
            }

            var fileExtension = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (fileExtension != ".csv" && fileExtension != ".xlsx" && fileExtension != ".xls")
            {
                result.Success = false;
                result.Message = "Only CSV or Excel files are supported for grade imports.";
                return result;
            }

            var lecturer = await _context.Lecturers.FirstOrDefaultAsync(l => l.UserId == lecturerUserId);
            if (lecturer == null)
            {
                result.Success = false;
                result.Message = "Lecturer record not found.";
                return result;
            }

            var course = await _context.Courses.FirstOrDefaultAsync(c => c.CourseId == courseId);
            if (course == null)
            {
                result.Success = false;
                result.Message = "Course not found.";
                return result;
            }

            if (course.LecturerId != lecturer.LecturerId)
            {
                result.Success = false;
                result.Message = "You are not allowed to import grades for this course.";
                return result;
            }

            List<GradeImportModel> gradeRows;
            try
            {
                gradeRows = fileExtension == ".csv"
                    ? await ParseGradeCsvFile(file)
                    : ParseGradeExcelFile(file);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to parse grade file {FileName} for course {CourseId}", file.FileName, courseId);
                result.Success = false;
                result.Message = "Unable to read grade file. Please verify the format and try again.";
                return result;
            }

            if (!gradeRows.Any())
            {
                result.Success = false;
                result.Message = "No grade rows were found in the file.";
                return result;
            }

            var enrollments = await _context.StudentCourses
                .Where(sc => sc.CourseId == courseId)
                .Include(sc => sc.Student)
                    .ThenInclude(s => s.User)
                .ToListAsync();

            if (!enrollments.Any())
            {
                result.Success = false;
                result.Message = "There are no students enrolled in this course.";
                return result;
            }

            var enrollmentLookup = enrollments
                .Where(e => e.Student?.User?.StudentCode != null)
                .GroupBy(e => NormalizeStudentCode(e.Student!.User!.StudentCode!))
                .ToDictionary(g => g.Key, g => g.First());

            var updatedCount = 0;
            var skippedCount = 0;

            for (int i = 0; i < gradeRows.Count; i++)
            {
                var rowNumber = i + 2; // Skip header row
                var row = gradeRows[i];
                var studentCode = row.StudentCode?.Trim();

                if (string.IsNullOrWhiteSpace(studentCode))
                {
                    result.Errors.Add($"Row {rowNumber}: Missing student code.");
                    skippedCount++;
                    continue;
                }

                if (!TryNormalizeGrade(row.GradeValue, out var gradeValue, out var gradeError))
                {
                    result.Errors.Add($"Row {rowNumber}: {gradeError}");
                    skippedCount++;
                    continue;
                }

                var lookupKey = NormalizeStudentCode(studentCode);
                if (!enrollmentLookup.TryGetValue(lookupKey, out var enrollment))
                {
                    result.Errors.Add($"Row {rowNumber}: Student code '{studentCode}' is not enrolled in this course.");
                    skippedCount++;
                    continue;
                }

                enrollment.Grade = gradeValue;
                updatedCount++;
            }

            if (updatedCount > 0)
            {
                await _context.SaveChangesAsync();
            }

            result.Success = updatedCount > 0;
            result.ImportedCount = updatedCount;
            result.SkippedCount = skippedCount;
            result.Message = updatedCount > 0
                ? $"Updated grades for {updatedCount} students. Skipped {skippedCount} rows."
                : "No grades were updated.";

            return result;
        }

        private async Task<List<UserImportModel>> ParseCsvFile(IFormFile file)
        {
            var users = new List<UserImportModel>();

            using var reader = new StreamReader(file.OpenReadStream());
            var content = await reader.ReadToEndAsync();
            _logger.LogInformation($"CSV Content length: {content.Length}");

            // Reset stream
            file.OpenReadStream().Position = 0;

            using var reader2 = new StreamReader(file.OpenReadStream());
            using var csv = new CsvReader(reader2, new CsvConfiguration(CultureInfo.InvariantCulture)
            {
                HeaderValidated = null,
                MissingFieldFound = null,
                HasHeaderRecord = false // CSV file doesn't have header row
            });

            await foreach (var record in csv.GetRecordsAsync<UserImportModel>())
            {
                users.Add(record);
            }

            _logger.LogInformation($"Parsed {users.Count} records from CSV file");
            return users;
        }

        private List<UserImportModel> ParseExcelFile(IFormFile file)
        {
            var users = new List<UserImportModel>();

            ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
            using var package = new ExcelPackage(file.OpenReadStream());
            var worksheet = package.Workbook.Worksheets[0];

            // Skip header row
            for (int row = 2; row <= worksheet.Dimension.End.Row; row++)
            {
                var user = new UserImportModel
                {
                    Name = worksheet.Cells[row, 1].Text?.Trim(),
                    Email = worksheet.Cells[row, 2].Text?.Trim(),
                    Password = worksheet.Cells[row, 3].Text?.Trim(),
                    Role = worksheet.Cells[row, 4].Text?.Trim(),
                    StudentCode = worksheet.Cells[row, 5].Text?.Trim(),
                    DateOfBirth = ParseDate(worksheet.Cells[row, 6].Text),
                    Phone = worksheet.Cells[row, 7].Text?.Trim(),
                    Gender = worksheet.Cells[row, 8].Text?.Trim(),
                    Address = worksheet.Cells[row, 9].Text?.Trim(),
                    MajorName = worksheet.Cells[row, 10].Text?.Trim(),
                    DepartmentName = worksheet.Cells[row, 11].Text?.Trim()
                };

                users.Add(user);
            }

            return users;
        }

        private DateTime? ParseDate(string dateString)
        {
            if (string.IsNullOrWhiteSpace(dateString))
                return null;

            if (DateTime.TryParse(dateString, out var date))
                return date;

            return null;
        }

        private async Task<List<GradeImportModel>> ParseGradeCsvFile(IFormFile file)
        {
            var grades = new List<GradeImportModel>();

            using var reader = new StreamReader(file.OpenReadStream());
            using var csv = new CsvReader(reader, new CsvConfiguration(CultureInfo.InvariantCulture)
            {
                HeaderValidated = null,
                MissingFieldFound = null,
                PrepareHeaderForMatch = args => args.Header?.Trim()
            });

            await foreach (var record in csv.GetRecordsAsync<GradeImportModel>())
            {
                grades.Add(record);
            }

            return grades;
        }

        private List<GradeImportModel> ParseGradeExcelFile(IFormFile file)
        {
            var grades = new List<GradeImportModel>();

            ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
            using var package = new ExcelPackage(file.OpenReadStream());
            var worksheet = package.Workbook.Worksheets[0];

            if (worksheet?.Dimension == null)
            {
                return grades;
            }

            for (int row = 2; row <= worksheet.Dimension.End.Row; row++)
            {
                grades.Add(new GradeImportModel
                {
                    StudentCode = worksheet.Cells[row, 1].Text?.Trim(),
                    GradeValue = worksheet.Cells[row, 2].Text?.Trim()
                });
            }

            return grades;
        }

        private static bool TryNormalizeGrade(string? input, out decimal normalizedGrade, out string error)
        {
            normalizedGrade = 0;
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(input))
            {
                error = "Grade value is required.";
                return false;
            }

            var normalizedInput = input.Trim();
            if (!(decimal.TryParse(normalizedInput, NumberStyles.Float, CultureInfo.InvariantCulture, out normalizedGrade)
                || decimal.TryParse(normalizedInput, NumberStyles.Float, CultureInfo.CurrentCulture, out normalizedGrade)))
            {
                error = $"Unable to parse grade value '{input}'.";
                return false;
            }

            normalizedGrade = Math.Round(normalizedGrade, 2, MidpointRounding.AwayFromZero);

            if (normalizedGrade < 0 || normalizedGrade > 100)
            {
                error = $"Grade {normalizedGrade} must be between 0 and 100.";
                return false;
            }

            return true;
        }

        private static string NormalizeStudentCode(string studentCode)
        {
            return studentCode.Trim().ToLowerInvariant();
        }

        private async Task InvalidateUserStatsCache()
        {
            _cache.Remove(USER_STATS_CACHE_KEY);
            await Task.CompletedTask;
        }
    }

    public class UserImportModel
    {
        [CsvHelper.Configuration.Attributes.Index(0)]
        public string? Name { get; set; }
        [CsvHelper.Configuration.Attributes.Index(1)]
        public string? Email { get; set; }
        [CsvHelper.Configuration.Attributes.Index(2)]
        public string? Password { get; set; }
        [CsvHelper.Configuration.Attributes.Index(3)]
        public string? Role { get; set; }
        [CsvHelper.Configuration.Attributes.Index(4)]
        public string? StudentCode { get; set; }
        [CsvHelper.Configuration.Attributes.Index(5)]
        public DateTime? DateOfBirth { get; set; }
        [CsvHelper.Configuration.Attributes.Index(6)]
        public string? Phone { get; set; }
        [CsvHelper.Configuration.Attributes.Index(7)]
        public string? Gender { get; set; }
        [CsvHelper.Configuration.Attributes.Index(8)]
        public string? Address { get; set; }
        [CsvHelper.Configuration.Attributes.Index(9)]
        public string? MajorName { get; set; }
        [CsvHelper.Configuration.Attributes.Index(10)]
        public string? DepartmentName { get; set; }
    }

    public class GradeImportModel
    {
        [CsvHelper.Configuration.Attributes.Name("StudentCode")]
        public string? StudentCode { get; set; }

        [CsvHelper.Configuration.Attributes.Name("Grade")]
        public string? GradeValue { get; set; }
    }
}
