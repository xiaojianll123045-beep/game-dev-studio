public partial class Employee
{
    private int _projectsCompleted;
    private int _highScoreProjects;
    private int? _streakBeforeCompletion;

    private void SetProjectsCompleted(int value)
    {
        // Releases increment these counters in sequence. Saved counters are assigned before the
        // employee joins the active roster and must not replay historical ambition effects.
        bool release = !IsFounder && value == _projectsCompleted + 1 &&
            Services.EmployeeManager?.Employees.Contains(this) == true;
        _projectsCompleted = value;
        _streakBeforeCompletion = release ? SuccessStreak : null;
        if (!release) return;
        // A completion starts as a failure. Only the following score increment can extend its prior streak.
        SuccessStreak = 0;
        StaffMonthsWithoutResults = 0;
    }

    private void SetHighScoreProjects(int value)
    {
        int? previousStreak = _streakBeforeCompletion;
        _streakBeforeCompletion = null;
        bool success = value == _highScoreProjects + 1;
        _highScoreProjects = value;
        if (!success || previousStreak is not int streak) return;
        SuccessStreak = streak + 1;
        var rules = StaffPolicy.Current;
        if (SuccessStreak >= rules.SuccessesForAmbition)
            ChangeDisposition(false, rules.AmbitionPerSuccess, "staff.project_success");
    }
}
