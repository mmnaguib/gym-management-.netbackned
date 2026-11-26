using System.ComponentModel.DataAnnotations;

namespace gym.Data.Models
{
    public class StaffTypePermission
    {
        public int Id { get; set; }
            [Required] public string StaffType { get; set; } = "";
            [Required] public string PermissionKey { get; set; } = "";
            [Required] public string Value { get; set; } = "";
    }
}
