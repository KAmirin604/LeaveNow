using LeaveNow.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace LeaveNow.Infrastructure.Resumes;

public sealed class ResumeFileStore(IOptions<StorageOptions> options)
{
    private string OriginalPath => Path.GetFullPath(Path.Combine(options.Value.DataDirectory, "resumes", "original.pdf"));
    public string? ExistingOriginalPath => File.Exists(OriginalPath) ? OriginalPath : null;

    /// <summary>Saves (replacing) the user's uploaded resume. Returns its absolute path.</summary>
    public async Task<string> SaveOriginalAsync(byte[] pdf, CancellationToken cancellationToken)
    {
        var path = OriginalPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, pdf, cancellationToken);
        return path;
    }
}
