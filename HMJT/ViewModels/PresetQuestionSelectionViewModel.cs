using HMJT.Models;

namespace HMJT.ViewModels;

// Represents the preset questions available for a custom game.
public class PresetQuestionSelectionViewModel
{
    public int GameId { get; set; }

    public string GameName { get; set; } = string.Empty;

    // Contains the IDs selected by the user.
    public List<int> SelectedPresetQuestionIds { get; set; } = new();

    // Contains the preset questions available for selection.
    public List<PresetQuestionItemViewModel> AvailableQuestions
        { get; set; } = new();
}

// Represents a preset question without exposing its correct answer.
public class PresetQuestionItemViewModel
{
    public int PresetQuestionId { get; set; }

    public string QuestionText { get; set; } = string.Empty;

    public string Category { get; set; } = string.Empty;

    public Difficulty Difficulty { get; set; }
}