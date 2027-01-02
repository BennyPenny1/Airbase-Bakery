using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Binders;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>
/// Reads checkboxes. One sent as something other than true or false, which only a made-up form does, is still refused,
/// but counts as not ticked when the page is shown again. Otherwise the page can't draw its checkbox and crashes.
/// </summary>
internal sealed class CheckboxBinder(SimpleTypeModelBinder usual) : IModelBinder
{
    public async Task BindModelAsync(ModelBindingContext context)
    {
        await usual.BindModelAsync(context);
        if (context.ModelState.GetFieldValidationState(context.ModelName) == ModelValidationState.Invalid)
        {
            context.ModelState.SetModelValue(context.ModelName, new ValueProviderResult("false"));
        }
    }

    internal sealed class Provider : IModelBinderProvider
    {
        public IModelBinder? GetBinder(ModelBinderProviderContext context) =>
            context.Metadata.ModelType == typeof(bool)
                ? new CheckboxBinder(new SimpleTypeModelBinder(typeof(bool), context.Services.GetRequiredService<ILoggerFactory>()))
                : null;
    }
}
