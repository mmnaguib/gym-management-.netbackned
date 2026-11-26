using gym.Data.Models;

public enum PlanStatus { Draft, Published }
public class Exercise
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string MuscleGroup { get; set; } = ""; // صدر/ظهر/أرجل/أكتاف/ذراعين/بطن/كارديو
    public string Level { get; set; } = "";        // مبتدئ/متوسط/متقدم
    public string? Equipment { get; set; }
    public string? VideoUrl { get; set; }
    public string? Notes { get; set; }
    public int CreatedByCaptainId { get; set; }
}

public class TrainingPlan
{
    public int Id { get; set; }
    public int TraineeId { get; set; }
    public Trainee? Trainee { get; set; }
    public PlanStatus Status { get; set; } = PlanStatus.Draft;
    public string? Goal { get; set; }            // "خسارة وزن" / "زيادة كتلة عضلية" ...
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public List<TrainingPlanDay> Days { get; set; } = new();
}

public class TrainingPlanDay
{
    public int Id { get; set; }
    public int TrainingPlanId { get; set; }
    public TrainingPlan? TrainingPlan { get; set; }
    public int DayOfWeek { get; set; } // 0..6
    public string Title { get; set; } = "";
    public List<TrainingPlanExercise> Exercises { get; set; } = new();
}

public class TrainingPlanExercise
{
    public int Id { get; set; }
    public int TrainingPlanDayId { get; set; }
    public TrainingPlanDay? TrainingPlanDay { get; set; }
    public int? ExerciseId { get; set; }          // لو مختار من المكتبة
    public string Name { get; set; } = "";        // نسخة ثابتة من الاسم وقت الإضافة
    public int Sets { get; set; }
    public int Reps { get; set; }
    public int? RestSeconds { get; set; }
}

public class NutritionPlan
{
    public int Id { get; set; }
    public int TraineeId { get; set; }
    public Trainee? Trainee { get; set; }
    public PlanStatus Status { get; set; } = PlanStatus.Draft;
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public int Calories { get; set; }
    public int Protein { get; set; }
    public int Carbs { get; set; }
    public int Fat { get; set; }
    public List<NutritionMeal> Meals { get; set; } = new();
}

public class NutritionMeal
{
    public int Id { get; set; }
    public int NutritionPlanId { get; set; }
    public NutritionPlan? NutritionPlan { get; set; }
    public string Name { get; set; } = "";
    public int Calories { get; set; }
    public string Description { get; set; } = "";
}

public class BodyMeasurement
{
    public int Id { get; set; }
    public int TraineeId { get; set; }
    public Trainee? Trainee { get; set; }
    public DateOnly Date { get; set; }
    public decimal Weight { get; set; }
    public decimal Height { get; set; }


}

public class TrainingPlanTemplate
{
    public int Id { get; set; }
    public int CaptainId { get; set; }
    public string Name { get; set; } = "";
    public List<TrainingPlanTemplateDay> Days { get; set; } = new();
}
public class TrainingPlanTemplateDay
{
    public int Id { get; set; }
    public int TrainingPlanTemplateId { get; set; }
    public int DayOfWeek { get; set; }
    public string Title { get; set; } = "";
    public List<TrainingPlanTemplateExercise> Exercises { get; set; } = new();
}
public class TrainingPlanTemplateExercise
{
    public int Id { get; set; }
    public int TrainingPlanTemplateDayId { get; set; }
    public int? ExerciseId { get; set; }
    public string Name { get; set; } = "";
    public int Sets { get; set; }
    public int Reps { get; set; }
    public int? RestSeconds { get; set; }
}
public class TraineeIntake
{
    public int Id { get; set; }
    public int TraineeId { get; set; }
    public Trainee Trainee { get; set; } = null!;

    // 1. الأهداف والالتزام
    public decimal? TargetWeight { get; set; }
    public string? PrimaryGoal { get; set; }       // خسارة دهون، بناء عضل، لياقة...
    public string? ExperienceLevel { get; set; }   // مبتدئ، متوسط، متقدم
    public int? WorkoutDaysPerWeek { get; set; }   // 2 - 6 أيام
    public string? Goals { get; set; }             // تفاصيل إضافية

    // 2. الصحة ونمط الحياة
    public string? Injuries { get; set; }          // إصابات أو مشاكل صحية
    public string? ActivityLevel { get; set; }     // طبيعة الشغل (مكتبي، حركة متوسطة، مجهود بدني)
    public decimal? SleepHours { get; set; }       // ساعات النوم

    // 3. التغذية
    public int? MealsPerDay { get; set; }          // عدد الوجبات المفضلة
    public string? FoodAllergies { get; set; }     // حساسية طعام (ألبان، جلوتين، مكسرات...)
    public string? LikedFoods { get; set; }
    public string? DislikedFoods { get; set; }

    public DateTime CompletedAt { get; set; }
}

public class CompletedExercise
{
    public int Id { get; set; }
    public int TraineeId { get; set; }
    public int TrainingPlanExerciseId { get; set; }
    public DateOnly Date { get; set; }
}