using Ripieno.Core.Io;
using Xunit;

namespace Ripieno.Core.Tests;

public class EditedCopiesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("editedcopies").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void An_organ_without_marker_is_not_ours()
    {
        string organ = Path.Combine(_dir, "Pibrac.organ");
        File.WriteAllText(organ, "[Organ]");
        Assert.False(EditedCopies.IsOurs(organ));
    }

    [Fact]
    public void Marked_organ_is_ours()
    {
        string organ = Path.Combine(_dir, "Pibrac (modificato).organ");
        File.WriteAllText(organ, "[Organ]");
        EditedCopies.MarkOurs(organ, "Pibrac.organ");
        Assert.True(EditedCopies.IsOurs(organ));
    }

    [Fact]
    public void Copy_name_is_beside_the_original_and_never_taken()
    {
        string organ = Path.Combine(_dir, "Pibrac.organ");
        string first = EditedCopies.NextCopyPath(organ);
        Assert.Equal(Path.Combine(_dir, "Pibrac (modificato).organ"), first);

        File.WriteAllText(first, "x");
        Assert.Equal(Path.Combine(_dir, "Pibrac (modificato 2).organ"), EditedCopies.NextCopyPath(organ));
    }
}
