using Turbo.Core.Storage;
using Xunit;

namespace Turbo.Core.Tests;

public class AppPathsTests
{
    [Fact]
    public void Root_usa_a_pasta_indicada_e_a_cria()
    {
        var dir = Path.Combine(Path.GetTempPath(), "turbo-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            AppPaths.Override = dir;
            Assert.Equal(dir, AppPaths.Root);
            Assert.True(Directory.Exists(dir));
            Assert.Equal(Path.Combine(dir, "state.json"), AppPaths.File("state.json"));
        }
        finally
        {
            AppPaths.Override = null;
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
