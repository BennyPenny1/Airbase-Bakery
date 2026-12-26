using System.ComponentModel.DataAnnotations;

namespace AirbaseBakery.Core.Models;

/// <summary>What sort of bake it is. Saved by name, so the order here can change but the names can't. Only the owner sees it for now.</summary>
public enum ProductType
{
    [Display(Name = "Cinnamon roll")]
    CinnamonRoll,

    [Display(Name = "Dinner roll")]
    DinnerRoll,

    [Display(Name = "Cookie")]
    Cookie,

    [Display(Name = "Other")]
    Other
}
