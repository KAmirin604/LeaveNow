using LeaveNow.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace LeaveNow.Infrastructure.Resumes;

public sealed class ResumeFileStore(IOptions<StorageOptions> options)
{
    /// <summary>Saves (replacing) the user's uploaded resume. Returns its absolute path.</summary>
    public async Task<string> SaveOriginalAsync(byte[] pdf, CancellationToken cancellationToken)
    {
        var directory = Path.Combine(options.Value.DataDirectory, "resumes");
        Directory.CreateDirectory(directory);
        var path = Path.GetFullPath(Path.Combine(directory, "original.pdf"));
        await File.WriteAllBytesAsync(path, pdf, cancellationToken);
        return path;
    }
}
