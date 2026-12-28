// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace MQTTnet.Analyzers;

/// <summary>
///     Reports <c>string.IsNullOrEmpty</c>. The method is resolved via its symbol so that
///     <c>String.IsNullOrEmpty</c>, <c>using static System.String</c> and method groups are found as well.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class StringIsNullOrEmptyAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "MQTTNET0001";

    static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        "string.IsNullOrEmpty instead of string.IsNullOrWhiteSpace",
        "Use string.IsNullOrWhiteSpace instead of string.IsNullOrEmpty",
        "MQTTnet.CodingGuidelines",
        DiagnosticSeverity.Error,
        true,
        "A blank string passes string.IsNullOrEmpty and is then treated like a real value. If spaces are valid, e.g. in topics or payloads, disable the rule for that line and state the reason.");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);

        context.RegisterOperationAction(c => Analyze(c, ((IInvocationOperation)c.Operation).TargetMethod), OperationKind.Invocation);
        context.RegisterOperationAction(c => Analyze(c, ((IMethodReferenceOperation)c.Operation).Method), OperationKind.MethodReference);
    }

    static void Analyze(OperationAnalysisContext context, IMethodSymbol method)
    {
        if (method.Name == nameof(string.IsNullOrEmpty) && method.ContainingType?.SpecialType == SpecialType.System_String)
        {
            context.ReportDiagnostic(Diagnostic.Create(Rule, context.Operation.Syntax.GetLocation()));
        }
    }
}
