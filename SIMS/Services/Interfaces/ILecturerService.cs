using SIMS.Models;
using SIMS.Models.ViewModels;

namespace SIMS.Services.Interfaces
{
    public interface ILecturerService
    {
        Task<List<LecturerCourseViewModel>?> GetLecturerCoursesAsync(string userId);
        Task<(Course? Course, List<StudentCourse>? Enrollments)> GetCourseStudentsAsync(string userId, int courseId);
        Task<(bool Success, string Message)> UpdateStudentGradeAsync(string userId, int courseId, int studentId, decimal? grade);
        Task<(User? User, Lecturer? Lecturer)> GetLecturerProfileAsync(string userId);
    }
}
