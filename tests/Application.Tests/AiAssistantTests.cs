using Application.Core.Models;
using Application.Core.Services;
using Xunit;

namespace Application.Tests;

public class AiAssistantTests
{
    private readonly IAiSoftwareAssistant _assistant = new AiSoftwareAssistant();

    [Fact]
    public async Task Analyze_Known_Browser_Brave_Returns_Correct_Safety_And_Category()
    {
        var brave = T.Sw("Brave", "1.65.122", "Brave Software, Inc", location: @"C:\Program Files\BraveSoftware\Brave-Browser\Application");
        var result = await _assistant.AnalyzeSoftwareAsync(brave);

        Assert.Equal("Navigateur Web", result.Category);
        Assert.Equal(UninstallSafetyLevel.SafeToUninstall, result.SafetyLevel);
        Assert.Contains("Brave", result.Summary);
        Assert.Contains("🟢", result.SafetyBadgeText);
    }

    [Fact]
    public async Task Analyze_Shared_Dependency_Visual_C_Redistributable_Warns_User()
    {
        var vc = T.Sw("Microsoft Visual C++ 2015-2022 Redistributable (x64) - 14.38.33135", "14.38.33135", "Microsoft Corporation");
        var result = await _assistant.AnalyzeSoftwareAsync(vc);

        Assert.Equal(UninstallSafetyLevel.SharedDependency, result.SafetyLevel);
        Assert.Contains("Dépendance Partagée", result.SafetyBadgeText);
        Assert.Contains("Déconseillé", result.UninstallAdvice);
    }

    [Fact]
    public async Task Analyze_System_Component_Flags_Critical()
    {
        var sys = T.Sw("Windows Subsystem for Linux", "2.1.5", "Microsoft Corporation", system: true);
        var result = await _assistant.AnalyzeSoftwareAsync(sys);

        Assert.Equal(UninstallSafetyLevel.CriticalComponent, result.SafetyLevel);
        Assert.Contains("🔴", result.SafetyBadgeText);
    }

    [Fact]
    public async Task Ask_Question_Offline_Provides_Detailed_Answer()
    {
        var python = T.Sw("Python 3.12.2 (64-bit)", "3.12.2", "Python Software Foundation") with { DevTool = DevToolKind.Python };

        var roleAnswer = await _assistant.AskQuestionAsync(python, "À quoi sert cette application ?", Array.Empty<AiChatMessage>());
        Assert.Contains("Python", roleAnswer);
        Assert.Contains("Catégorie", roleAnswer);

        var safetyAnswer = await _assistant.AskQuestionAsync(python, "Est-ce sans risque de la désinstaller ?", Array.Empty<AiChatMessage>());
        Assert.Contains("Sécurité de désinstallation", safetyAnswer);

        var perfAnswer = await _assistant.AskQuestionAsync(python, "Quel est son impact sur le démarrage et les performances ?", Array.Empty<AiChatMessage>());
        Assert.Contains("Impact système", perfAnswer);
    }

    [Fact]
    public async Task Settings_Update_Reflects_In_Assistant()
    {
        var assistant = new AiSoftwareAssistant();
        assistant.UpdateSettings(new AiSettings
        {
            Provider = "Gemini",
            ApiKey = "test-key-123",
            ModelName = "gemini-1.5-flash"
        });

        Assert.Equal("Gemini", assistant.CurrentSettings.Provider);
        Assert.Equal("test-key-123", assistant.CurrentSettings.ApiKey);
        Assert.Equal("gemini-1.5-flash", assistant.CurrentSettings.ModelName);
    }
}
