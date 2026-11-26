using System.ComponentModel.DataAnnotations;

namespace gym.Data.Dtos
{
    public class PermissionDto
    {            [Required] public string StaffType { get; set; } = "";
            [Required] public string PermissionKey { get; set; } = "";
            [Required] public string Value { get; set; } = "";
        

    }
}
