using System.Reflection;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;

namespace BookFlow.Api.Diagnostics;

public class DevelopmentOnlyControllerFeatureProvider : IApplicationFeatureProvider<ControllerFeature>
{
    private readonly bool _isDevelopment;

    public DevelopmentOnlyControllerFeatureProvider(bool isDevelopment)
    {
        _isDevelopment = isDevelopment;
    }

    public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
    {
        if (_isDevelopment)
        {
            return;
        }

        for (var i = feature.Controllers.Count - 1; i >= 0; i--)
        {
            var controller = feature.Controllers[i];
            if (controller.IsDefined(typeof(DevelopmentOnlyAttribute), inherit: true) ||
                controller.Name.StartsWith("Diagnostics", StringComparison.OrdinalIgnoreCase))
            {
                feature.Controllers.RemoveAt(i);
            }
        }
    }
}
