namespace PhysioLink.Application.DTOs.Exercises
{
    public class ExerciseCompletionDto
    {
        public Guid ExerciseAssignmentId { get; set; }

        // Clinic-local day, serialized as "yyyy-MM-dd".
        public DateOnly Day { get; set; }
        public int Rating { get; set; }
        public DateTime CompletedAt { get; set; }
    }
}
