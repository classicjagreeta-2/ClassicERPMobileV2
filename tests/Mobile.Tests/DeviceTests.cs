using Mobile.Common;
using Xunit;

namespace Mobile.Tests;

public class DeviceTests
{
    [Fact] public void Activation_code_has_ten_characters_in_two_groups()
    {
        var c = DeviceRepository.NewCode();
        Assert.Matches("^[A-HJ-NP-Z2-9]{5}-[A-HJ-NP-Z2-9]{5}$", c);
        Assert.NotEqual(c, DeviceRepository.NewCode());
    }

    [Fact] public void Code_typed_loosely_gives_the_same_hash()
    {
        Assert.Equal(DeviceRepository.NormCode("abcde-fghjk"), DeviceRepository.NormCode(" ABCDE FGHJK "));
    }

    [Fact] public void Device_id_written_differently_is_the_same_phone() =>
        Assert.Equal(DeviceRepository.DeviceKey("e10f 575b-12:ab"), DeviceRepository.DeviceKey("E10F575B12AB"));

    [Fact] public void Secret_hash_matches_only_its_secret()
    {
        var s = DeviceRepository.NewSecret();
        Assert.Equal(DeviceRepository.SecretHash(s), DeviceRepository.SecretHash(s));
        Assert.NotEqual(DeviceRepository.SecretHash(s), DeviceRepository.SecretHash(DeviceRepository.NewSecret()));
    }

    [Fact] public void Five_failures_lock_one_phone_but_not_another()
    {
        var g = new FailGate(5, 15);
        for (int i = 0; i < 4; i++) g.Fail("phoneA|1.1.1.1");
        Assert.False(g.IsLocked("phoneA|1.1.1.1"));
        g.Fail("phoneA|1.1.1.1");
        Assert.True(g.IsLocked("phoneA|1.1.1.1"));
        Assert.False(g.IsLocked("phoneB|1.1.1.1"));
        g.Clear("phoneA|1.1.1.1");
        Assert.False(g.IsLocked("phoneA|1.1.1.1"));
    }
}
