using Hangfire;

namespace TuXinh.Persistence.Jobs;

/// <summary>Module khai báo job định kỳ của mình (ẩn tin hết hạn, gửi email gộp...). Host gọi lúc khởi động.</summary>
public interface IRecurringJobsRegistration
{
    void Register(IRecurringJobManager jobs);
}
