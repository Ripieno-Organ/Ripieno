using Ripieno.Player.Engine.Loading.Import;

namespace Ripieno.Player.Tests;

/// <summary>Which missing samples an import may leave silent: the noises that come with the Hauptwerk program, never a pipe.</summary>
public class HauptwerkOwnNoiseTests
{
    [Theory]
    [InlineData(@"OrganInstallationPackages\000001\StAnnesMoseley-CustomOrganDesignModule-KeyActionNoise\036-C.wav", true)]
    [InlineData(@"OrganInstallationPackages\000001\StAnnesMoseley-CustomOrganDesignModule-BlowerNoise\036-C.wav", true)]
    [InlineData(@"OrganInstallationPackages\000002\Noises\TremulantActionNoise\036-C.wav", true)]
    // A pipe of St. Anne's, and a noise of the organ's own set, are still asked for
    [InlineData(@"OrganInstallationPackages\000002\Principal8\036-C.wav", false)]
    [InlineData(@"OrganInstallationPackages\001632\KeyActionNoise\036-C.wav", false)]
    public void OnlyTheNoisesOfTheHauptwerkProgramAreLeftSilent(string sample, bool silent) => Assert.Equal(silent, OrganImporter.IsHauptwerkOwnNoise(sample));
}
