using LeaveNow.Core.Tailoring;

namespace LeaveNow.Infrastructure.Tailoring;

public class TailoredResume
{
    public int Id { get; set; }
    public int JobPostingId { get; set; }
    public required TailoredContent Content { get; set; }
    /// <summary>Absolute path of the rendered PDF, <c>data/resumes/{jobId}.pdf</c>.</summary>
    public required string PdfPath { get; set; }
    /// <summary>True when the verifier found no unsupported claim.</summary>
    public bool Verified { get; set; }
    public List<string> UnsupportedClaims { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>When the PDF went to Telegram; null until then.</summary>
    public DateTimeOffset? SentAt { get; set; }
}
