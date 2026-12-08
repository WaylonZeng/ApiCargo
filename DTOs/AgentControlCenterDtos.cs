namespace ApiCargo.DTOs;

public class CreateProjectRequestDto
{
    public string Name { get; set; } = "";
    public string Goal { get; set; } = "";
    public string Description { get; set; } = "";
    public string UnderstandingSupplement { get; set; } = "";
    public string Owner { get; set; } = "";
    public int Priority { get; set; }
    public bool AutoGenerateSubKeys { get; set; } = true;
    public bool AutoConfirmAndPlan { get; set; }
    public string MainAgentTemplateId { get; set; } = "";
    public string WorkspacePath { get; set; } = "";
}
