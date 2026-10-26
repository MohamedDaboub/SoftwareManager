namespace Application.Core.Models;

/// <summary>Reconnaît les outils de développement à partir du nom/éditeur. Heuristique pure, sans accès disque.</summary>
public static class DevToolClassifier
{
    public static DevToolKind Classify(string? name, string? publisher)
    {
        if (string.IsNullOrWhiteSpace(name)) return DevToolKind.None;
        var n = name.ToLowerInvariant();
        var p = (publisher ?? "").ToLowerInvariant();

        if (n.Contains(".net framework")) return DevToolKind.DotNetFramework;
        if (n.Contains(".net sdk") || n.Contains(".net core sdk") || n.Contains("dotnet sdk")) return DevToolKind.DotNetSdk;
        if (n.Contains(".net runtime") || n.Contains(".net core runtime") || n.Contains("windows desktop runtime")
            || n.Contains("asp.net core") || n.Contains(".net host") || n.Contains("shared framework"))
            return DevToolKind.DotNetRuntime;

        if (n.Contains("visual c++") && n.Contains("redistributable")) return DevToolKind.VcRedistributable;
        if (n.Contains("visual studio code")) return DevToolKind.None;
        if (n.Contains("visual studio") && n.Contains("build tools")) return DevToolKind.VisualStudioBuildTools;
        if (n.Contains("microsoft build tools")) return DevToolKind.VisualStudioBuildTools;
        if (n.Contains("visual studio")) return DevToolKind.VisualStudio;
        if (n.Contains("msbuild")) return DevToolKind.MSBuild;
        if (n.Contains("windows software development kit") || n.StartsWith("windows sdk")) return DevToolKind.WindowsSdk;

        if (n.StartsWith("cmake")) return DevToolKind.CMake;
        if (n.StartsWith("ninja")) return DevToolKind.Ninja;
        if (n.Contains("mingw") || n.Contains("msys2") || n.StartsWith("gcc")) return DevToolKind.Gcc;
        if (n.Contains("llvm") || n.StartsWith("clang")) return DevToolKind.Clang;

        if (n.StartsWith("python")) return DevToolKind.Python;
        if (n.StartsWith("node.js") || n.StartsWith("nodejs")) return DevToolKind.NodeJs;
        if (n.Contains("jdk") || n.Contains("java(tm)") || n.StartsWith("java ") || n.Contains("openjdk")
            || n.Contains("temurin") || n.Contains("corretto") || n.Contains("java runtime") || n.Contains("jre "))
            return DevToolKind.Java;
        if (n == "git" || n.StartsWith("git ") || n.Contains("git for windows") || n.Contains("github desktop")) return DevToolKind.Git;
        if (n.StartsWith("rust ") || n.Contains("rustup")) return DevToolKind.Rust;
        if (n.StartsWith("go programming language")) return DevToolKind.Go;

        _ = p;
        return DevToolKind.None;
    }
}
