using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace AirbaseBakery.UI.Infrastructure;

public static class ModelStateExtensions
{
    /// <summary>Forgets the checks on one form, for pages that hold several and only received another.</summary>
    public static void ClearPrefix(this ModelStateDictionary modelState, string prefix)
    {
        foreach (string key in modelState.Keys.Where(k =>
                     k.Equals(prefix, StringComparison.Ordinal) ||
                     k.StartsWith(prefix + ".", StringComparison.Ordinal)).ToList())
        {
            modelState.Remove(key);
        }
    }
}
