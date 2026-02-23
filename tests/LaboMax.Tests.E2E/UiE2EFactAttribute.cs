using System;
using Xunit;

namespace LaboMax.Tests.E2E;

[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class UiE2EFactAttribute : FactAttribute
{
    public UiE2EFactAttribute()
    {
        var enabled = string.Equals(
            Environment.GetEnvironmentVariable("LABOMAX_UI_E2E"),
            "1",
            StringComparison.OrdinalIgnoreCase);

        if (!enabled)
        {
            Skip = "Set LABOMAX_UI_E2E=1 and build LaboMax.UI to run WinUI E2E tests.";
        }
    }
}
