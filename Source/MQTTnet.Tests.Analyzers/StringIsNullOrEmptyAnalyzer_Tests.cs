// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MQTTnet.Analyzers;

namespace MQTTnet.Tests.Analyzers;

// ReSharper disable InconsistentNaming
[TestClass]
public sealed class StringIsNullOrEmptyAnalyzer_Tests
{
    [TestMethod]
    [DataRow("string.IsNullOrEmpty(value)")]
    [DataRow("String.IsNullOrEmpty(value)")]
    [DataRow("IsNullOrEmpty(value)")]
    [DataRow("new[] { value }.Any(string.IsNullOrEmpty)")]
    public async Task Report_IsNullOrEmpty(string expression)
    {
        var diagnostics = await Analyze($"public static bool Check(string value) => {expression};");

        Assert.HasCount(1, diagnostics);
        Assert.AreEqual(StringIsNullOrEmptyAnalyzer.DiagnosticId, diagnostics[0].Id);
        Assert.AreEqual(DiagnosticSeverity.Error, diagnostics[0].Severity);
    }

    [TestMethod]
    public async Task Ignore_IsNullOrWhiteSpace()
    {
        Assert.IsEmpty(await Analyze("public static bool Check(string value) => string.IsNullOrWhiteSpace(value);"));
    }

    [TestMethod]
    public async Task Ignore_Same_Method_Name_On_Other_Type()
    {
        Assert.IsEmpty(
            await Analyze(
                """
                static class Other { public static bool IsNullOrEmpty(string value) => value == null; }
                public static bool Check(string value) => Other.IsNullOrEmpty(value);
                """));
    }

    [TestMethod]
    public async Task Ignore_Suppressed_Line()
    {
        Assert.IsEmpty(
            await Analyze(
                """
                #pragma warning disable MQTTNET0001 // Reason
                public static bool Check(string value) => string.IsNullOrEmpty(value);
                #pragma warning restore MQTTNET0001
                """));
    }

    static async Task<ImmutableArray<Diagnostic>> Analyze(string members)
    {
        var source = $$"""
            using System;
            using System.Linq;
            using static System.String;

            public static class TestClass
            {
            {{members}}
            }
            """;

        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))!.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => MetadataReference.CreateFromFile(path));

        var compilation = CSharpCompilation.Create(
            "AnalyzerTest",
            [CSharpSyntaxTree.ParseText(source)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        // A test source which does not compile must not count as "nothing reported".
        Assert.IsEmpty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        return await compilation.WithAnalyzers([new StringIsNullOrEmptyAnalyzer()]).GetAnalyzerDiagnosticsAsync();
    }
}
