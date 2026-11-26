using System.ComponentModel.DataAnnotations;

namespace gym.Data.Dtos
{
    public class ScanCardDto { public string CardNumber { get; set; } = ""; }
    public class ManualCheckInDto {[Required] public int TraineeId { get; set; }}
}
