using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;

namespace MauDevVR.UdonProfiler.Editor
{
    public static class UdonInstrumenter
    {
        public const string FieldMarker = "/*UP_FIELD*/";
        public const string BeginMarker = "/*UP_BEGIN*/";
        public const string EndMarker = "/*UP_END*/";
        public const string WrapVoidMarker = "/*UP_WRAP_VOID*/";
        public const string RetBlockMarker = "/*UP_RET_BLOCK*/";
        public const string ExprBodyMarker = "/*UP_EXPR_BODY*/";
        public const string ProfilerFieldName = "__udonProfiler";

        public class DiscoveredMethod
        {
            public string className;
            public string methodName;
            public string fullKey;
            public int statementCount;
            public bool isTrivial;
            public bool isInstrumented;
            public bool selected;
        }

        public class DiscoveredScript
        {
            public string assetPath;
            public string fullPath;
            public bool hasAnyInstrumented;
            public readonly List<DiscoveredMethod> methods = new List<DiscoveredMethod>();
        }

        public struct SampleRegistration
        {
            public int id;
            public string fullKey;
        }

        public struct DiffLine
        {
            public char kind;
            public string text;
        }

        public static string BackupRootPath
        {
            get { return Path.Combine(Path.GetFullPath("Library"), "UdonProfilerBackups"); }
        }

        public static List<DiscoveredScript> DiscoverScripts(string folderPath)
        {
            List<DiscoveredScript> results = new List<DiscoveredScript>();
            if (string.IsNullOrEmpty(folderPath) || !Directory.Exists(folderPath))
            {
                return results;
            }

            string projectRoot = Path.GetFullPath(".");
            string[] files = Directory.GetFiles(folderPath, "*.cs", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < files.Length; i++)
            {
                string fullPath = Path.GetFullPath(files[i]);
                if (ShouldSkipPath(fullPath)) continue;

                string source = File.ReadAllText(fullPath, Encoding.UTF8);
                SyntaxTree tree = CSharpSyntaxTree.ParseText(source);
                CompilationUnitSyntax root = tree.GetCompilationUnitRoot();

                List<DiscoveredMethod> methods = new List<DiscoveredMethod>();
                bool anyInstrumented = false;

                foreach (ClassDeclarationSyntax cls in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
                {
                    if (HasModifier(cls.Modifiers, SyntaxKind.AbstractKeyword)) continue;
                    if (!InheritsUdonSharpBehaviour(cls)) continue;

                    string className = cls.Identifier.ValueText;
                    foreach (MemberDeclarationSyntax member in cls.Members)
                    {
                        MethodDeclarationSyntax method = member as MethodDeclarationSyntax;
                        if (method == null) continue;
                        if (HasModifier(method.Modifiers, SyntaxKind.AbstractKeyword) ||
                            HasModifier(method.Modifiers, SyntaxKind.ExternKeyword))
                        {
                            continue;
                        }
                        if (method.Body == null && method.ExpressionBody == null) continue;

                        string methodName = method.Identifier.ValueText;
                        string fullKey = className + "." + methodName;
                        string methodText = method.ToFullString();
                        bool instrumented = methodText.Contains(BeginMarker) || methodText.Contains(EndMarker);
                        if (instrumented) anyInstrumented = true;

                        int stmtCount = CountStatements(method);
                        bool trivial = stmtCount <= 2 || method.ExpressionBody != null;

                        methods.Add(new DiscoveredMethod
                        {
                            className = className,
                            methodName = methodName,
                            fullKey = fullKey,
                            statementCount = stmtCount,
                            isTrivial = trivial,
                            isInstrumented = instrumented,
                            selected = instrumented || !trivial
                        });
                    }
                }

                if (methods.Count > 0)
                {
                    DiscoveredScript scriptEntry = new DiscoveredScript
                    {
                        assetPath = MakeRelativePath(projectRoot, fullPath),
                        fullPath = fullPath,
                        hasAnyInstrumented = anyInstrumented
                    };
                    scriptEntry.methods.AddRange(methods);
                    results.Add(scriptEntry);
                }
            }

            return results;
        }

        public static string InstrumentSource(
            string source,
            HashSet<string> selectedFullKeys,
            ref int nextSampleId,
            List<SampleRegistration> registrations,
            out bool changed)
        {
            changed = false;
            if (string.IsNullOrEmpty(source) || selectedFullKeys == null || selectedFullKeys.Count == 0)
            {
                return source;
            }

            string cleanSource = source;
            if (source.Contains(BeginMarker) || source.Contains(EndMarker) || source.Contains(FieldMarker))
            {
                cleanSource = RemoveInstrumentation(source, out _);
            }

            SyntaxTree tree = CSharpSyntaxTree.ParseText(cleanSource);
            CompilationUnitSyntax root = tree.GetCompilationUnitRoot();

            InstrumentRewriter rewriter = new InstrumentRewriter(selectedFullKeys, nextSampleId, registrations);
            SyntaxNode rewritten = rewriter.Visit(root);
            nextSampleId = rewriter.NextSampleId;

            if (!rewriter.AnyChanged)
            {
                return source;
            }

            string result = rewritten.ToFullString();
            changed = !string.Equals(result, source, StringComparison.Ordinal);
            return result;
        }

        public static string RemoveInstrumentation(string source, out bool changed)
        {
            changed = false;
            if (string.IsNullOrEmpty(source)) return source;

            if (!source.Contains(FieldMarker) &&
                !source.Contains(BeginMarker) &&
                !source.Contains(EndMarker) &&
                !source.Contains(WrapVoidMarker) &&
                !source.Contains(RetBlockMarker) &&
                !source.Contains(ExprBodyMarker))
            {
                return source;
            }

            SyntaxTree tree = CSharpSyntaxTree.ParseText(source);
            CompilationUnitSyntax root = tree.GetCompilationUnitRoot();

            RemoveRewriter rewriter = new RemoveRewriter();
            SyntaxNode rewritten = rewriter.Visit(root);
            string result = rewritten.ToFullString();
            changed = !string.Equals(result, source, StringComparison.Ordinal);
            return result;
        }

        public static List<DiffLine> BuildDiffPreview(string original, string modified, int contextLines = 2)
        {
            string[] a = SplitLines(original);
            string[] b = SplitLines(modified);
            int m = a.Length;
            int n = b.Length;

            int[,] lcs = new int[m + 1, n + 1];
            for (int i = m - 1; i >= 0; i--)
            {
                for (int j = n - 1; j >= 0; j--)
                {
                    if (string.Equals(a[i], b[j], StringComparison.Ordinal))
                    {
                        lcs[i, j] = lcs[i + 1, j + 1] + 1;
                    }
                    else
                    {
                        lcs[i, j] = lcs[i + 1, j] >= lcs[i, j + 1] ? lcs[i + 1, j] : lcs[i, j + 1];
                    }
                }
            }

            List<DiffLine> raw = new List<DiffLine>(m + n);
            int x = 0;
            int y = 0;
            while (x < m && y < n)
            {
                if (string.Equals(a[x], b[y], StringComparison.Ordinal))
                {
                    raw.Add(new DiffLine { kind = ' ', text = a[x] });
                    x++;
                    y++;
                }
                else if (lcs[x + 1, y] >= lcs[x, y + 1])
                {
                    raw.Add(new DiffLine { kind = '-', text = a[x] });
                    x++;
                }
                else
                {
                    raw.Add(new DiffLine { kind = '+', text = b[y] });
                    y++;
                }
            }
            while (x < m)
            {
                raw.Add(new DiffLine { kind = '-', text = a[x++] });
            }
            while (y < n)
            {
                raw.Add(new DiffLine { kind = '+', text = b[y++] });
            }

            bool[] keep = new bool[raw.Count];
            for (int i = 0; i < raw.Count; i++)
            {
                if (raw[i].kind == ' ') continue;
                int start = Math.Max(0, i - contextLines);
                int end = Math.Min(raw.Count - 1, i + contextLines);
                for (int k = start; k <= end; k++) keep[k] = true;
            }

            List<DiffLine> compact = new List<DiffLine>();
            bool skipping = false;
            for (int i = 0; i < raw.Count; i++)
            {
                if (keep[i])
                {
                    compact.Add(raw[i]);
                    skipping = false;
                }
                else if (!skipping)
                {
                    compact.Add(new DiffLine { kind = ' ', text = "..." });
                    skipping = true;
                }
            }

            return compact;
        }

        public static string CreateBackup(List<string> fullPaths)
        {
            if (fullPaths == null || fullPaths.Count == 0) return null;

            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            string backupDir = Path.Combine(BackupRootPath, stamp);
            int suffix = 1;
            while (Directory.Exists(backupDir))
            {
                backupDir = Path.Combine(BackupRootPath, stamp + "_" + suffix++);
            }
            Directory.CreateDirectory(backupDir);

            string projectRoot = Path.GetFullPath(".");
            StringBuilder manifest = new StringBuilder();

            for (int i = 0; i < fullPaths.Count; i++)
            {
                string src = Path.GetFullPath(fullPaths[i]);
                if (!File.Exists(src)) continue;

                string rel = MakeRelativePath(projectRoot, src);
                string dst = Path.Combine(backupDir, rel);
                string dstDir = Path.GetDirectoryName(dst);
                if (!string.IsNullOrEmpty(dstDir)) Directory.CreateDirectory(dstDir);
                File.Copy(src, dst, true);
                manifest.AppendLine(rel);
            }

            File.WriteAllText(Path.Combine(backupDir, "manifest.txt"), manifest.ToString(), new UTF8Encoding(false));
            return backupDir;
        }

        public static string[] ListBackups()
        {
            if (!Directory.Exists(BackupRootPath)) return Array.Empty<string>();
            string[] dirs = Directory.GetDirectories(BackupRootPath);
            Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
            Array.Reverse(dirs);
            return dirs;
        }

        public static int RestoreBackup(string backupDir)
        {
            if (string.IsNullOrEmpty(backupDir) || !Directory.Exists(backupDir)) return 0;

            string manifestPath = Path.Combine(backupDir, "manifest.txt");
            if (!File.Exists(manifestPath)) return 0;

            string projectRoot = Path.GetFullPath(".");
            string[] lines = File.ReadAllLines(manifestPath, Encoding.UTF8);
            int restored = 0;

            for (int i = 0; i < lines.Length; i++)
            {
                string rel = lines[i].Trim();
                if (string.IsNullOrEmpty(rel)) continue;

                string src = Path.Combine(backupDir, rel);
                string dst = Path.GetFullPath(Path.Combine(projectRoot, rel));
                if (!File.Exists(src)) continue;

                string dstDir = Path.GetDirectoryName(dst);
                if (!string.IsNullOrEmpty(dstDir)) Directory.CreateDirectory(dstDir);
                File.Copy(src, dst, true);
                restored++;
            }

            AssetDatabase.Refresh();
            return restored;
        }

        public static void WireSceneProfiler(List<SampleRegistration> registrations)
        {
            UdonProfiler profiler = UnityEngine.Object.FindObjectOfType<UdonProfiler>();
            if (profiler == null) return;

            if (registrations != null && registrations.Count > 0)
            {
                int needed = 0;
                for (int i = 0; i < registrations.Count; i++)
                {
                    if (registrations[i].id + 1 > needed) needed = registrations[i].id + 1;
                }
                if (needed > UdonProfiler.MaxCapacity) needed = UdonProfiler.MaxCapacity;

                string[] existing = profiler.sampleNames;
                int len = existing != null ? Math.Max(existing.Length, needed) : needed;
                if (len > UdonProfiler.MaxCapacity) len = UdonProfiler.MaxCapacity;

                string[] updated = new string[len];
                if (existing != null)
                {
                    Array.Copy(existing, updated, Math.Min(existing.Length, len));
                }
                for (int i = 0; i < registrations.Count; i++)
                {
                    int id = registrations[i].id;
                    if (id >= 0 && id < len)
                    {
                        updated[id] = registrations[i].fullKey;
                    }
                }
                profiler.sampleNames = updated;
                if (len > profiler.maxSamples) profiler.maxSamples = len;
                UdonSharpEditorUtility.CopyProxyToUdon(profiler);
                EditorUtility.SetDirty(profiler);
            }

            UdonSharpBehaviour[] behaviours = UnityEngine.Object.FindObjectsOfType<UdonSharpBehaviour>(true);
            for (int i = 0; i < behaviours.Length; i++)
            {
                UdonSharpBehaviour b = behaviours[i];
                if (b == null || b == profiler) continue;

                FieldInfo field = b.GetType().GetField(ProfilerFieldName, BindingFlags.Public | BindingFlags.Instance);
                if (field != null && field.FieldType == typeof(UdonProfiler))
                {
                    field.SetValue(b, profiler);
                    UdonSharpEditorUtility.CopyProxyToUdon(b);
                    EditorUtility.SetDirty(b);
                }
            }
        }

        public static bool RunSelfCheck(out string report)
        {
            const string sampleCode = @"using UdonSharp;
using UnityEngine;

namespace DemoTest
{
    public class SyntheticBehaviour : UdonSharpBehaviour
    {
        public void EarlyReturns(bool x, bool y)
        {
            if (x) return;
            if (y)
            {
                return;
            }
            DoWork();
        }

        public string NullAndValue(bool a)
        {
            if (a) return null;
            return Compute();
        }

        public int SwitchArms(int mode)
        {
            switch (mode)
            {
                case 0: return 10;
                case 1: return 20;
                default: return 30;
            }
        }

        public int FastAdd(int a, int b) => a + b;
        public void Ping() => DoWork();

        private void DoWork() { }
        private string Compute() { return ""ok""; }
    }
}
";
            HashSet<string> selected = new HashSet<string>(StringComparer.Ordinal)
            {
                "SyntheticBehaviour.EarlyReturns",
                "SyntheticBehaviour.NullAndValue",
                "SyntheticBehaviour.SwitchArms",
                "SyntheticBehaviour.FastAdd",
                "SyntheticBehaviour.Ping"
            };

            List<SampleRegistration> regs = new List<SampleRegistration>();
            int nextId = 0;
            string instrumented = InstrumentSource(sampleCode, selected, ref nextId, regs, out bool instChanged);
            if (!instChanged)
            {
                report = "FAIL: InstrumentSource reported changed=false.";
                return false;
            }

            if (instrumented.Contains("var __up_ret"))
            {
                report = "FAIL: Emitted 'var __up_ret' instead of explicit return type.";
                return false;
            }

            SyntaxTree instTree = CSharpSyntaxTree.ParseText(instrumented);
            foreach (Diagnostic d in instTree.GetDiagnostics())
            {
                if (d.Severity == DiagnosticSeverity.Error)
                {
                    report = "FAIL: Instrumented syntax error: " + d;
                    return false;
                }
            }

            CompilationUnitSyntax instRoot = instTree.GetCompilationUnitRoot();
            foreach (MethodDeclarationSyntax m in instRoot.DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                string name = m.Identifier.ValueText;
                if (!selected.Contains("SyntheticBehaviour." + name)) continue;

                foreach (ReturnStatementSyntax ret in m.DescendantNodes().OfType<ReturnStatementSyntax>())
                {
                    BlockSyntax parentBlock = ret.Parent as BlockSyntax;
                    if (parentBlock == null)
                    {
                        report = "FAIL: Return outside block in " + name + ".";
                        return false;
                    }
                    int idx = parentBlock.Statements.IndexOf(ret);
                    if (idx <= 0 || !parentBlock.Statements[idx - 1].ToFullString().Contains("EndSample"))
                    {
                        report = "FAIL: Return not preceded by EndSample in " + name + ".";
                        return false;
                    }
                }
            }

            string restored = RemoveInstrumentation(instrumented, out bool remChanged);
            if (!remChanged)
            {
                report = "FAIL: RemoveInstrumentation reported changed=false.";
                return false;
            }

            if (restored.Contains("/*UP_"))
            {
                report = "FAIL: Leftover /*UP_ markers after removal.";
                return false;
            }

            SyntaxTree remTree = CSharpSyntaxTree.ParseText(restored);
            foreach (Diagnostic d in remTree.GetDiagnostics())
            {
                if (d.Severity == DiagnosticSeverity.Error)
                {
                    report = "FAIL: Restored syntax error: " + d;
                    return false;
                }
            }

            report = "PASS: Instrumented " + regs.Count + " methods (covering all returns + expr bodies), verified 0 Roslyn syntax errors, and round-trip removed cleanly.";
            return true;
        }

        private static bool ShouldSkipPath(string fullPath)
        {
            string normalized = fullPath.Replace('\\', '/');
            if (normalized.IndexOf("/Editor/", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (normalized.IndexOf("/Library/", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (normalized.IndexOf("/Temp/", StringComparison.OrdinalIgnoreCase) >= 0) return true;

            string fileName = Path.GetFileName(fullPath);
            return string.Equals(fileName, "UdonProfiler.cs", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(fileName, "ProfilerOverlay.cs", StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasModifier(SyntaxTokenList modifiers, SyntaxKind kind)
        {
            for (int i = 0; i < modifiers.Count; i++)
            {
                if (modifiers[i].IsKind(kind)) return true;
            }
            return false;
        }

        private static bool InheritsUdonSharpBehaviour(ClassDeclarationSyntax cls)
        {
            if (cls.BaseList == null) return false;
            foreach (BaseTypeSyntax bt in cls.BaseList.Types)
            {
                string typeText = bt.Type.ToString().Trim();
                if (string.Equals(typeText, "UdonSharpBehaviour", StringComparison.Ordinal) ||
                    typeText.EndsWith(".UdonSharpBehaviour", StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static int CountStatements(MethodDeclarationSyntax method)
        {
            if (method.ExpressionBody != null) return 1;
            if (method.Body == null) return 0;

            int count = 0;
            foreach (SyntaxNode node in method.Body.DescendantNodes())
            {
                if (node is StatementSyntax && !(node is BlockSyntax))
                {
                    count++;
                }
            }
            return count;
        }

        private static bool IsVoidReturn(TypeSyntax returnType)
        {
            PredefinedTypeSyntax pts = returnType as PredefinedTypeSyntax;
            return pts != null && pts.Keyword.IsKind(SyntaxKind.VoidKeyword);
        }

        private static StatementSyntax ParseStatementWithTrivia(string code, string indent, string newline)
        {
            StatementSyntax stmt = SyntaxFactory.ParseStatement(code);
            return stmt
                .WithLeadingTrivia(SyntaxFactory.Whitespace(indent))
                .WithTrailingTrivia(SyntaxFactory.EndOfLine(newline));
        }

        private static string GetIndentOf(SyntaxNode node)
        {
            SyntaxTriviaList leading = node.GetLeadingTrivia();
            for (int i = leading.Count - 1; i >= 0; i--)
            {
                if (leading[i].IsKind(SyntaxKind.WhitespaceTrivia))
                {
                    return leading[i].ToString();
                }
            }
            return "        ";
        }

        private static string GetNewline(SyntaxNode node)
        {
            string full = node.SyntaxTree != null ? node.SyntaxTree.ToString() : "\n";
            return full.Contains("\r\n") ? "\r\n" : "\n";
        }

        private static string MakeRelativePath(string root, string fullPath)
        {
            Uri rootUri = new Uri(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar);
            Uri fileUri = new Uri(fullPath);
            string rel = Uri.UnescapeDataString(rootUri.MakeRelativeUri(fileUri).ToString());
            return rel.Replace('/', Path.DirectorySeparatorChar);
        }

        private static string[] SplitLines(string text)
        {
            if (string.IsNullOrEmpty(text)) return Array.Empty<string>();
            return text.Replace("\r\n", "\n").Split('\n');
        }

        private class InstrumentRewriter : CSharpSyntaxRewriter
        {
            private readonly HashSet<string> _selected;
            private readonly List<SampleRegistration> _registrations;
            public int NextSampleId { get; private set; }
            public bool AnyChanged { get; private set; }

            public InstrumentRewriter(
                HashSet<string> selected,
                int startSampleId,
                List<SampleRegistration> registrations)
            {
                _selected = selected;
                NextSampleId = startSampleId;
                _registrations = registrations;
            }

            public override SyntaxNode VisitClassDeclaration(ClassDeclarationSyntax node)
            {
                if (HasModifier(node.Modifiers, SyntaxKind.AbstractKeyword) || !InheritsUdonSharpBehaviour(node))
                {
                    return base.VisitClassDeclaration(node);
                }

                string className = node.Identifier.ValueText;
                bool hasSelectedMethod = false;
                bool hasProfilerField = false;

                foreach (MemberDeclarationSyntax member in node.Members)
                {
                    FieldDeclarationSyntax fd = member as FieldDeclarationSyntax;
                    if (fd != null)
                    {
                        foreach (VariableDeclaratorSyntax v in fd.Declaration.Variables)
                        {
                            if (string.Equals(v.Identifier.ValueText, ProfilerFieldName, StringComparison.Ordinal))
                            {
                                hasProfilerField = true;
                            }
                        }
                    }

                    MethodDeclarationSyntax md = member as MethodDeclarationSyntax;
                    if (md != null && _selected.Contains(className + "." + md.Identifier.ValueText))
                    {
                        hasSelectedMethod = true;
                    }
                }

                if (!hasSelectedMethod)
                {
                    return node;
                }

                List<MemberDeclarationSyntax> newMembers = new List<MemberDeclarationSyntax>(node.Members.Count + 1);
                if (!hasProfilerField)
                {
                    string indent = node.Members.Count > 0 ? GetIndentOf(node.Members[0]) : "        ";
                    string nl = GetNewline(node);
                    MemberDeclarationSyntax fieldDecl = SyntaxFactory.ParseMemberDeclaration(
                        indent + "public MauDevVR.UdonProfiler.UdonProfiler " + ProfilerFieldName + "; " + FieldMarker + nl);
                    newMembers.Add(fieldDecl);
                    AnyChanged = true;
                }

                for (int i = 0; i < node.Members.Count; i++)
                {
                    MemberDeclarationSyntax member = node.Members[i];
                    MethodDeclarationSyntax method = member as MethodDeclarationSyntax;
                    if (method != null &&
                        !HasModifier(method.Modifiers, SyntaxKind.AbstractKeyword) &&
                        !HasModifier(method.Modifiers, SyntaxKind.ExternKeyword) &&
                        _selected.Contains(className + "." + method.Identifier.ValueText))
                    {
                        string fullKey = className + "." + method.Identifier.ValueText;
                        int id = NextSampleId++;
                        _registrations.Add(new SampleRegistration { id = id, fullKey = fullKey });
                        member = InstrumentMethod(method, id);
                        AnyChanged = true;
                    }
                    newMembers.Add(member);
                }

                return node.WithMembers(SyntaxFactory.List(newMembers));
            }

            private MethodDeclarationSyntax InstrumentMethod(MethodDeclarationSyntax method, int id)
            {
                string methodIndent = GetIndentOf(method);
                string bodyIndent = methodIndent + "    ";
                string nl = GetNewline(method);
                bool isVoid = IsVoidReturn(method.ReturnType);
                string beginCode = "if (" + ProfilerFieldName + " != null) " + ProfilerFieldName + ".BeginSample(" + id + "); " + BeginMarker;
                string endCode = "if (" + ProfilerFieldName + " != null) " + ProfilerFieldName + ".EndSample(" + id + "); " + EndMarker;

                if (method.ExpressionBody != null)
                {
                    string exprText = method.ExpressionBody.Expression.ToString().Trim();
                    List<StatementSyntax> stmts = new List<StatementSyntax>();
                    stmts.Add(ParseStatementWithTrivia(beginCode, bodyIndent, nl));

                    if (isVoid)
                    {
                        stmts.Add(ParseStatementWithTrivia(exprText + ";", bodyIndent, nl));
                        stmts.Add(ParseStatementWithTrivia(endCode, bodyIndent, nl));
                    }
                    else
                    {
                        string retType = method.ReturnType.ToString().Trim();
                        stmts.Add(ParseStatementWithTrivia(retType + " __up_ret_0 = " + exprText + ";", bodyIndent, nl));
                        stmts.Add(ParseStatementWithTrivia(endCode, bodyIndent, nl));
                        stmts.Add(ParseStatementWithTrivia("return __up_ret_0;", bodyIndent, nl));
                    }

                    BlockSyntax block = SyntaxFactory.Block(
                        SyntaxFactory.Token(
                            SyntaxFactory.TriviaList(SyntaxFactory.Whitespace(methodIndent)),
                            SyntaxKind.OpenBraceToken,
                            SyntaxFactory.TriviaList(SyntaxFactory.Space, SyntaxFactory.Comment(ExprBodyMarker), SyntaxFactory.EndOfLine(nl))),
                        SyntaxFactory.List(stmts),
                        SyntaxFactory.Token(
                            SyntaxFactory.TriviaList(SyntaxFactory.Whitespace(methodIndent)),
                            SyntaxKind.CloseBraceToken,
                            method.SemicolonToken.TrailingTrivia));

                    return method
                        .WithExpressionBody(null)
                        .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.None))
                        .WithBody(block);
                }

                if (method.Body == null) return method;

                MethodBodyRewriter bodyRewriter = new MethodBodyRewriter(id, method.ReturnType, bodyIndent, nl);
                BlockSyntax rewrittenBody = (BlockSyntax)bodyRewriter.Visit(method.Body);

                string stmtIndent = rewrittenBody.Statements.Count > 0
                    ? GetIndentOf(rewrittenBody.Statements[0])
                    : bodyIndent;

                List<StatementSyntax> finalStmts = new List<StatementSyntax>(rewrittenBody.Statements.Count + 2);
                finalStmts.Add(ParseStatementWithTrivia(beginCode, stmtIndent, nl));
                finalStmts.AddRange(rewrittenBody.Statements);

                if (isVoid)
                {
                    StatementSyntax last = finalStmts[finalStmts.Count - 1];
                    if (!(last is ReturnStatementSyntax) && !(last is ThrowStatementSyntax))
                    {
                        finalStmts.Add(ParseStatementWithTrivia(endCode, stmtIndent, nl));
                    }
                }

                return method.WithBody(rewrittenBody.WithStatements(SyntaxFactory.List(finalStmts)));
            }
        }

        private class MethodBodyRewriter : CSharpSyntaxRewriter
        {
            private readonly int _id;
            private readonly TypeSyntax _returnType;
            private readonly string _defaultIndent;
            private readonly string _nl;
            private int _retCounter;

            public MethodBodyRewriter(int id, TypeSyntax returnType, string defaultIndent, string nl)
            {
                _id = id;
                _returnType = returnType;
                _defaultIndent = defaultIndent;
                _nl = nl;
            }

            public override SyntaxNode VisitLocalFunctionStatement(LocalFunctionStatementSyntax node) => node;
            public override SyntaxNode VisitSimpleLambdaExpression(SimpleLambdaExpressionSyntax node) => node;
            public override SyntaxNode VisitParenthesizedLambdaExpression(ParenthesizedLambdaExpressionSyntax node) => node;
            public override SyntaxNode VisitAnonymousMethodExpression(AnonymousMethodExpressionSyntax node) => node;

            public override SyntaxNode VisitBlock(BlockSyntax node)
            {
                List<StatementSyntax> updated = new List<StatementSyntax>(node.Statements.Count + 2);
                string endCode = "if (" + ProfilerFieldName + " != null) " + ProfilerFieldName + ".EndSample(" + _id + "); " + EndMarker;

                for (int i = 0; i < node.Statements.Count; i++)
                {
                    StatementSyntax stmt = node.Statements[i];
                    ReturnStatementSyntax ret = stmt as ReturnStatementSyntax;
                    if (ret != null)
                    {
                        if (ret.Expression == null)
                        {
                            string indent = GetIndentOf(ret);
                            updated.Add(ParseStatementWithTrivia(endCode, indent, _nl));
                            updated.Add(ret);
                        }
                        else
                        {
                            updated.Add(RewriteValueReturn(ret));
                        }
                    }
                    else
                    {
                        updated.Add((StatementSyntax)Visit(stmt));
                    }
                }

                return node.WithStatements(SyntaxFactory.List(updated));
            }

            public override SyntaxNode VisitReturnStatement(ReturnStatementSyntax node)
            {
                string indent = GetIndentOf(node);
                if (indent.Length == 0) indent = _defaultIndent;
                string endCode = "if (" + ProfilerFieldName + " != null) " + ProfilerFieldName + ".EndSample(" + _id + "); " + EndMarker;

                if (node.Expression == null)
                {
                    string innerIndent = indent + "    ";
                    BlockSyntax wrapped = SyntaxFactory.Block(
                        SyntaxFactory.Token(
                            node.GetLeadingTrivia(),
                            SyntaxKind.OpenBraceToken,
                            SyntaxFactory.TriviaList(SyntaxFactory.Space, SyntaxFactory.Comment(WrapVoidMarker), SyntaxFactory.EndOfLine(_nl))),
                        SyntaxFactory.List(new[]
                        {
                            ParseStatementWithTrivia(endCode, innerIndent, _nl),
                            ParseStatementWithTrivia("return;", innerIndent, _nl)
                        }),
                        SyntaxFactory.Token(
                            SyntaxFactory.TriviaList(SyntaxFactory.Whitespace(indent)),
                            SyntaxKind.CloseBraceToken,
                            node.GetTrailingTrivia()));
                    return wrapped;
                }

                return RewriteValueReturn(node);
            }

            private BlockSyntax RewriteValueReturn(ReturnStatementSyntax node)
            {
                string indent = GetIndentOf(node);
                if (indent.Length == 0) indent = _defaultIndent;
                string innerIndent = indent + "    ";
                string varName = "__up_ret_" + (_retCounter++);
                string retType = _returnType.ToString().Trim();
                string exprText = node.Expression.ToString().Trim();
                string endCode = "if (" + ProfilerFieldName + " != null) " + ProfilerFieldName + ".EndSample(" + _id + "); " + EndMarker;

                return SyntaxFactory.Block(
                    SyntaxFactory.Token(
                        node.GetLeadingTrivia(),
                        SyntaxKind.OpenBraceToken,
                        SyntaxFactory.TriviaList(SyntaxFactory.Space, SyntaxFactory.Comment(RetBlockMarker), SyntaxFactory.EndOfLine(_nl))),
                    SyntaxFactory.List(new[]
                    {
                        ParseStatementWithTrivia(retType + " " + varName + " = " + exprText + ";", innerIndent, _nl),
                        ParseStatementWithTrivia(endCode, innerIndent, _nl),
                        ParseStatementWithTrivia("return " + varName + ";", innerIndent, _nl)
                    }),
                    SyntaxFactory.Token(
                        SyntaxFactory.TriviaList(SyntaxFactory.Whitespace(indent)),
                        SyntaxKind.CloseBraceToken,
                        node.GetTrailingTrivia()));
            }
        }

        private class RemoveRewriter : CSharpSyntaxRewriter
        {
            public override SyntaxNode VisitFieldDeclaration(FieldDeclarationSyntax node)
            {
                if (node.ToFullString().Contains(FieldMarker))
                {
                    return null;
                }
                return base.VisitFieldDeclaration(node);
            }

            public override SyntaxNode VisitMethodDeclaration(MethodDeclarationSyntax node)
            {
                if (node.Body != null && node.Body.OpenBraceToken.TrailingTrivia.ToFullString().Contains(ExprBodyMarker))
                {
                    ExpressionSyntax restoredExpr = ExtractExpressionFromExprBody(node.Body);
                    if (restoredExpr != null)
                    {
                        ArrowExpressionClauseSyntax arrow = SyntaxFactory.ArrowExpressionClause(
                            SyntaxFactory.Token(SyntaxFactory.TriviaList(SyntaxFactory.Space), SyntaxKind.EqualsGreaterThanToken, SyntaxFactory.TriviaList(SyntaxFactory.Space)),
                            restoredExpr);
                        SyntaxToken semi = SyntaxFactory.Token(
                            SyntaxFactory.TriviaList(),
                            SyntaxKind.SemicolonToken,
                            node.Body.CloseBraceToken.TrailingTrivia);

                        return node
                            .WithParameterList(node.ParameterList.WithCloseParenToken(
                                node.ParameterList.CloseParenToken.WithTrailingTrivia(SyntaxFactory.TriviaList())))
                            .WithExpressionBody(arrow)
                            .WithBody(null)
                            .WithSemicolonToken(semi);
                    }
                }

                return base.VisitMethodDeclaration(node);
            }

            public override SyntaxNode VisitBlock(BlockSyntax node)
            {
                string braceTrivia = node.OpenBraceToken.TrailingTrivia.ToFullString();

                if (braceTrivia.Contains(WrapVoidMarker))
                {
                    for (int i = 0; i < node.Statements.Count; i++)
                    {
                        ReturnStatementSyntax ret = node.Statements[i] as ReturnStatementSyntax;
                        if (ret != null)
                        {
                            return ret
                                .WithLeadingTrivia(node.GetLeadingTrivia())
                                .WithTrailingTrivia(node.GetTrailingTrivia());
                        }
                    }
                }

                if (braceTrivia.Contains(RetBlockMarker))
                {
                    for (int i = 0; i < node.Statements.Count; i++)
                    {
                        LocalDeclarationStatementSyntax local = node.Statements[i] as LocalDeclarationStatementSyntax;
                        if (local != null &&
                            local.Declaration.Variables.Count > 0 &&
                            local.Declaration.Variables[0].Initializer != null)
                        {
                            ExpressionSyntax expr = local.Declaration.Variables[0].Initializer.Value;
                            return SyntaxFactory.ReturnStatement(
                                    SyntaxFactory.Token(SyntaxFactory.TriviaList(), SyntaxKind.ReturnKeyword, SyntaxFactory.TriviaList(SyntaxFactory.Space)),
                                    expr.WithLeadingTrivia(SyntaxFactory.TriviaList()),
                                    SyntaxFactory.Token(SyntaxKind.SemicolonToken))
                                .WithLeadingTrivia(node.GetLeadingTrivia())
                                .WithTrailingTrivia(node.GetTrailingTrivia());
                        }
                    }
                }

                List<StatementSyntax> cleaned = new List<StatementSyntax>(node.Statements.Count);
                for (int i = 0; i < node.Statements.Count; i++)
                {
                    StatementSyntax stmt = node.Statements[i];
                    if (IsMarkerIfStatement(stmt)) continue;

                    StatementSyntax visited = (StatementSyntax)Visit(stmt);
                    if (visited != null) cleaned.Add(visited);
                }

                return node.WithStatements(SyntaxFactory.List(cleaned));
            }

            private static bool IsMarkerIfStatement(StatementSyntax stmt)
            {
                if (!(stmt is IfStatementSyntax)) return false;
                string txt = stmt.ToFullString();
                return txt.Contains(BeginMarker) || txt.Contains(EndMarker);
            }

            private static ExpressionSyntax ExtractExpressionFromExprBody(BlockSyntax body)
            {
                for (int i = 0; i < body.Statements.Count; i++)
                {
                    StatementSyntax stmt = body.Statements[i];
                    if (IsMarkerIfStatement(stmt)) continue;

                    LocalDeclarationStatementSyntax local = stmt as LocalDeclarationStatementSyntax;
                    if (local != null &&
                        local.Declaration.Variables.Count > 0 &&
                        local.Declaration.Variables[0].Initializer != null)
                    {
                        return local.Declaration.Variables[0].Initializer.Value;
                    }

                    ExpressionStatementSyntax exprStmt = stmt as ExpressionStatementSyntax;
                    if (exprStmt != null)
                    {
                        return exprStmt.Expression;
                    }
                }
                return null;
            }
        }
    }

    public class InstrumenterWindow : EditorWindow
    {
        private string _scanFolder = "Assets";
        private string _searchFilter = "";
        private bool _skipTrivial = true;
        private List<UdonInstrumenter.DiscoveredScript> _scripts = new List<UdonInstrumenter.DiscoveredScript>();
        private readonly List<PreviewFile> _previewFiles = new List<PreviewFile>();
        private string[] _backupDirs = Array.Empty<string>();
        private int _selectedBackupIdx;
        private string _statusMessage = "Click 'Scan' to discover UdonSharpBehaviour scripts.";
        private MessageType _statusType = MessageType.Info;
        private bool _previewIsRemoval;

        private Vector2 _scriptsScroll;
        private Vector2 _previewScroll;

        private class PreviewFile
        {
            public string assetPath;
            public string fullPath;
            public string newContent;
            public List<UdonInstrumenter.DiffLine> diff;
        }

        [MenuItem("Tools/Udon Profiler/Auto Instrumenter", priority = 1)]
        public static void OpenWindow()
        {
            InstrumenterWindow win = GetWindow<InstrumenterWindow>("Udon Auto Instrumenter");
            win.minSize = new Vector2(720f, 460f);
            win.Show();
        }

        private void OnEnable()
        {
            RefreshBackupList();
        }

        private void OnGUI()
        {
            DrawTopBar();
            DrawFilterBar();
            DrawBackupBar();

            EditorGUILayout.HelpBox(_statusMessage, _statusType);

            DrawScriptsList();
            DrawDiffPreview();
            DrawActionBar();
        }

        private void DrawTopBar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            EditorGUILayout.LabelField("Folder:", GUILayout.Width(46f));
            _scanFolder = EditorGUILayout.TextField(_scanFolder, GUILayout.ExpandWidth(true));
            if (GUILayout.Button("Scan", EditorStyles.toolbarButton, GUILayout.Width(58f)))
            {
                ScanFolder();
            }
            if (GUILayout.Button("Run Self-Check", EditorStyles.toolbarButton, GUILayout.Width(104f)))
            {
                bool ok = UdonInstrumenter.RunSelfCheck(out string report);
                _statusMessage = report;
                _statusType = ok ? MessageType.Info : MessageType.Error;
                Debug.Log("[UdonProfiler SelfCheck] " + report);
            }
            EditorGUILayout.EndHorizontal();
        }

        private void DrawFilterBar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);

            bool newSkip = GUILayout.Toggle(_skipTrivial, "Skip trivial (<= 2 stmts)", GUILayout.Width(168f));
            if (newSkip != _skipTrivial)
            {
                _skipTrivial = newSkip;
                ApplyTrivialFilterToSelection();
            }

            EditorGUILayout.LabelField("Filter:", GUILayout.Width(38f));
            _searchFilter = EditorGUILayout.TextField(_searchFilter, EditorStyles.toolbarSearchField, GUILayout.Width(160f));

            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Select All", GUILayout.Width(76f))) SetAllSelected(true);
            if (GUILayout.Button("Select None", GUILayout.Width(84f))) SetAllSelected(false);

            EditorGUILayout.EndHorizontal();
        }

        private void DrawBackupBar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            EditorGUILayout.LabelField("Backups:", GUILayout.Width(56f));
            if (_backupDirs.Length == 0)
            {
                EditorGUILayout.LabelField("None (created in Library/UdonProfilerBackups/)", EditorStyles.miniLabel);
            }
            else
            {
                string[] labels = new string[_backupDirs.Length];
                for (int i = 0; i < _backupDirs.Length; i++)
                {
                    labels[i] = Path.GetFileName(_backupDirs[i]);
                }
                _selectedBackupIdx = Mathf.Clamp(_selectedBackupIdx, 0, labels.Length - 1);
                _selectedBackupIdx = EditorGUILayout.Popup(_selectedBackupIdx, labels, EditorStyles.toolbarPopup, GUILayout.Width(180f));
                if (GUILayout.Button("Restore Backup", EditorStyles.toolbarButton, GUILayout.Width(100f)))
                {
                    string targetDir = _backupDirs[_selectedBackupIdx];
                    if (EditorUtility.DisplayDialog(
                        "Restore Backup",
                        "Restore original scripts from backup '" + Path.GetFileName(targetDir) + "'?\nCurrent modified scripts in that backup will be overwritten.",
                        "Restore",
                        "Cancel"))
                    {
                        int count = UdonInstrumenter.RestoreBackup(targetDir);
                        _statusMessage = "Restored " + count + " file(s) from " + Path.GetFileName(targetDir) + ".";
                        _statusType = MessageType.Info;
                        ScanFolder();
                    }
                }
            }

            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Refresh Backups", EditorStyles.toolbarButton, GUILayout.Width(104f)))
            {
                RefreshBackupList();
            }
            EditorGUILayout.EndHorizontal();
        }

        private void DrawScriptsList()
        {
            EditorGUILayout.LabelField("Discovered UdonSharpBehaviours (" + _scripts.Count + ")", EditorStyles.boldLabel);
            _scriptsScroll = EditorGUILayout.BeginScrollView(_scriptsScroll, GUILayout.Height(175f));

            if (_scripts.Count == 0)
            {
                EditorGUILayout.LabelField("No UdonSharpBehaviour scripts loaded. Click 'Scan'.", EditorStyles.miniLabel);
            }
            else
            {
                string filter = _searchFilter != null ? _searchFilter.Trim() : "";
                for (int s = 0; s < _scripts.Count; s++)
                {
                    UdonInstrumenter.DiscoveredScript script = _scripts[s];
                    EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                    EditorGUILayout.LabelField(
                        script.assetPath + (script.hasAnyInstrumented ? "  [Instrumented]" : ""),
                        EditorStyles.boldLabel);

                    for (int m = 0; m < script.methods.Count; m++)
                    {
                        UdonInstrumenter.DiscoveredMethod meth = script.methods[m];
                        if (filter.Length > 0 && meth.fullKey.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            continue;
                        }

                        EditorGUILayout.BeginHorizontal();
                        meth.selected = EditorGUILayout.ToggleLeft(
                            meth.fullKey + "  (" + meth.statementCount + " stmts)",
                            meth.selected,
                            GUILayout.ExpandWidth(true));
                        if (meth.isInstrumented)
                        {
                            GUILayout.Label("[Instrumented]", EditorStyles.miniLabel, GUILayout.Width(90f));
                        }
                        if (meth.isTrivial)
                        {
                            GUILayout.Label("[Trivial]", EditorStyles.miniLabel, GUILayout.Width(54f));
                        }
                        EditorGUILayout.EndHorizontal();
                    }

                    EditorGUILayout.EndVertical();
                }
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawDiffPreview()
        {
            EditorGUILayout.LabelField("Diff Preview (" + _previewFiles.Count + " file(s))", EditorStyles.boldLabel);
            _previewScroll = EditorGUILayout.BeginScrollView(_previewScroll, GUILayout.ExpandHeight(true));

            if (_previewFiles.Count == 0)
            {
                EditorGUILayout.LabelField("Click 'Preview Instrument' or 'Preview Remove' to inspect changes.", EditorStyles.miniLabel);
            }
            else
            {
                for (int f = 0; f < _previewFiles.Count; f++)
                {
                    PreviewFile pf = _previewFiles[f];
                    EditorGUILayout.LabelField("=== " + pf.assetPath + " ===", EditorStyles.boldLabel);
                    for (int d = 0; d < pf.diff.Count; d++)
                    {
                        UdonInstrumenter.DiffLine line = pf.diff[d];
                        Color prev = GUI.contentColor;
                        if (line.kind == '+') GUI.contentColor = new Color(0.45f, 0.95f, 0.55f);
                        else if (line.kind == '-') GUI.contentColor = new Color(1f, 0.48f, 0.48f);
                        else GUI.contentColor = new Color(0.75f, 0.78f, 0.82f);

                        EditorGUILayout.LabelField(line.kind + " " + line.text, EditorStyles.miniLabel);
                        GUI.contentColor = prev;
                    }
                }
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawActionBar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);

            GUI.enabled = _scripts.Count > 0;
            if (GUILayout.Button("Preview Instrument", EditorStyles.toolbarButton, GUILayout.Width(124f)))
            {
                BuildInstrumentPreview(out _);
            }

            if (GUILayout.Button("Apply Instrumentation", EditorStyles.toolbarButton, GUILayout.Width(140f)))
            {
                ApplyInstrumentation();
            }

            GUILayout.Space(12f);

            if (GUILayout.Button("Preview Remove", EditorStyles.toolbarButton, GUILayout.Width(112f)))
            {
                BuildRemovePreview();
            }

            if (GUILayout.Button("Remove Instrumentation", EditorStyles.toolbarButton, GUILayout.Width(148f)))
            {
                ApplyRemoval();
            }
            GUI.enabled = true;

            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
        }

        private void ScanFolder()
        {
            _scripts = UdonInstrumenter.DiscoverScripts(_scanFolder);
            _previewFiles.Clear();
            ApplyTrivialFilterToSelection();
            _statusMessage = "Found " + _scripts.Count + " UdonSharpBehaviour script(s) under '" + _scanFolder + "'.";
            _statusType = MessageType.Info;
        }

        private void ApplyTrivialFilterToSelection()
        {
            for (int s = 0; s < _scripts.Count; s++)
            {
                List<UdonInstrumenter.DiscoveredMethod> methods = _scripts[s].methods;
                for (int m = 0; m < methods.Count; m++)
                {
                    if (_skipTrivial && methods[m].isTrivial && !methods[m].isInstrumented)
                    {
                        methods[m].selected = false;
                    }
                    else if (!methods[m].isTrivial)
                    {
                        methods[m].selected = true;
                    }
                }
            }
        }

        private void SetAllSelected(bool selected)
        {
            for (int s = 0; s < _scripts.Count; s++)
            {
                List<UdonInstrumenter.DiscoveredMethod> methods = _scripts[s].methods;
                for (int m = 0; m < methods.Count; m++)
                {
                    if (selected && _skipTrivial && methods[m].isTrivial)
                    {
                        methods[m].selected = false;
                    }
                    else
                    {
                        methods[m].selected = selected;
                    }
                }
            }
        }

        private List<UdonInstrumenter.SampleRegistration> BuildInstrumentPreview(out List<UdonInstrumenter.SampleRegistration> regs)
        {
            _previewFiles.Clear();
            _previewIsRemoval = false;
            regs = new List<UdonInstrumenter.SampleRegistration>();

            HashSet<string> selectedKeys = new HashSet<string>(StringComparer.Ordinal);
            for (int s = 0; s < _scripts.Count; s++)
            {
                for (int m = 0; m < _scripts[s].methods.Count; m++)
                {
                    if (_scripts[s].methods[m].selected)
                    {
                        selectedKeys.Add(_scripts[s].methods[m].fullKey);
                    }
                }
            }

            int nextId = 0;
            for (int s = 0; s < _scripts.Count; s++)
            {
                UdonInstrumenter.DiscoveredScript script = _scripts[s];
                string original = File.ReadAllText(script.fullPath, Encoding.UTF8);
                string modified = UdonInstrumenter.InstrumentSource(original, selectedKeys, ref nextId, regs, out bool changed);
                if (changed)
                {
                    _previewFiles.Add(new PreviewFile
                    {
                        assetPath = script.assetPath,
                        fullPath = script.fullPath,
                        newContent = modified,
                        diff = UdonInstrumenter.BuildDiffPreview(original, modified)
                    });
                }
            }

            _statusMessage = "Dry-run preview: " + _previewFiles.Count + " file(s) would be instrumented (" + regs.Count + " method(s)).";
            _statusType = MessageType.Info;
            return regs;
        }

        private void BuildRemovePreview()
        {
            _previewFiles.Clear();
            _previewIsRemoval = true;

            for (int s = 0; s < _scripts.Count; s++)
            {
                UdonInstrumenter.DiscoveredScript script = _scripts[s];
                string original = File.ReadAllText(script.fullPath, Encoding.UTF8);
                string modified = UdonInstrumenter.RemoveInstrumentation(original, out bool changed);
                if (changed)
                {
                    _previewFiles.Add(new PreviewFile
                    {
                        assetPath = script.assetPath,
                        fullPath = script.fullPath,
                        newContent = modified,
                        diff = UdonInstrumenter.BuildDiffPreview(original, modified)
                    });
                }
            }

            _statusMessage = "Dry-run removal preview: " + _previewFiles.Count + " instrumented file(s) found.";
            _statusType = MessageType.Info;
        }

        private void ApplyInstrumentation()
        {
            List<UdonInstrumenter.SampleRegistration> regs = BuildInstrumentPreview(out _);
            if (_previewFiles.Count == 0)
            {
                _statusMessage = "Nothing to instrument (select at least one method).";
                _statusType = MessageType.Warning;
                return;
            }

            if (!EditorUtility.DisplayDialog(
                "Apply Udon Profiler Instrumentation",
                "Instrument " + _previewFiles.Count + " script(s) (" + regs.Count + " method(s))?\n\nA backup will be saved in Library/UdonProfilerBackups/ before modifying files.",
                "Backup & Apply",
                "Cancel"))
            {
                return;
            }

            WritePreviewFiles();
            UdonInstrumenter.WireSceneProfiler(regs);
            AssetDatabase.Refresh();
            RefreshBackupList();
            ScanFolder();
            _statusMessage = "Instrumented " + regs.Count + " method(s) with backup saved.";
            _statusType = MessageType.Info;
        }

        private void ApplyRemoval()
        {
            if (_previewFiles.Count == 0 || !_previewIsRemoval)
            {
                BuildRemovePreview();
            }

            if (_previewFiles.Count == 0)
            {
                _statusMessage = "No instrumented files found to clean.";
                _statusType = MessageType.Info;
                return;
            }

            if (!EditorUtility.DisplayDialog(
                "Remove Udon Profiler Instrumentation",
                "Remove instrumentation from " + _previewFiles.Count + " script(s)?\n\nA backup will be saved in Library/UdonProfilerBackups/ first.",
                "Backup & Remove",
                "Cancel"))
            {
                return;
            }

            WritePreviewFiles();
            AssetDatabase.Refresh();
            RefreshBackupList();
            ScanFolder();
            _statusMessage = "Removed instrumentation cleanly with backup saved.";
            _statusType = MessageType.Info;
        }

        private void WritePreviewFiles()
        {
            List<string> paths = new List<string>(_previewFiles.Count);
            for (int i = 0; i < _previewFiles.Count; i++) paths.Add(_previewFiles[i].fullPath);
            UdonInstrumenter.CreateBackup(paths);

            for (int i = 0; i < _previewFiles.Count; i++)
            {
                File.WriteAllText(_previewFiles[i].fullPath, _previewFiles[i].newContent, new UTF8Encoding(false));
            }
        }

        private void RefreshBackupList()
        {
            _backupDirs = UdonInstrumenter.ListBackups();
            _selectedBackupIdx = 0;
        }
    }
}
