using System;
using System.Collections.Generic;
using System.IO;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Codex.Rules;

/// <summary>A YAML file whose shape would exhaust the server that read it. It is a <see cref="YamlException"/>, so whatever reports a malformed file
/// reports this one the same way.</summary>
public sealed class YamlLimitException(Mark start, Mark end, string message) : YamlException(start, end, message);

/// <summary>
/// How YAML from anyone (a system, a pack, an uploaded homebrew zip) is read: deserialize from <see cref="Read"/>, never from the text itself. The
/// deserializer, and the code that walks what it gives, are recursive: a file nested deep enough overflows the stack, which cannot be caught and ends the
/// server. An alias is walked each time it is used, so a few hundred bytes of aliases to aliases stand for billions of nodes.
/// </summary>
public static class YamlLimits
{
    /// <summary>The deepest a list or map may be, with what its aliases stand for written out. The shipped files stay under a dozen.</summary>
    public const int MaxDepth = 64;

    /// <summary>The most nodes (scalars, lists, maps) a file's aliases may stand for together. The nodes the file writes out itself are not limited:
    /// they cost what its size says.</summary>
    public const int MaxAliasedNodes = 100_000;

    /// <summary>What a file came to: its deepest nesting, its nodes with every alias written out, and how many of those the aliases stand for.</summary>
    public readonly record struct Shape(int Depth, long Nodes, long AliasedNodes);

    /// <summary>The events of <paramref name="yaml"/>, counted as they are read, so there is no second pass. The one that goes past a limit is never
    /// handed out: reading it throws <see cref="YamlLimitException"/>.</summary>
    public static IParser Read(string yaml) => new LimitedParser(yaml);

    /// <summary>Reads the whole of <paramref name="yaml"/> and builds nothing.</summary>
    /// <exception cref="YamlLimitException">The file is nested too deeply, its aliases stand for too much, or one of them contains itself.</exception>
    public static Shape Measure(string yaml)
    {
        var parser = new LimitedParser(yaml);
        while (parser.MoveNext())
        {
        }

        return parser.Shape;
    }

    private sealed class LimitedParser(string yaml) : IParser
    {
        /// <summary>A node with an anchor: how many nodes it is and how many levels it has, or that it is still being read.</summary>
        private readonly record struct Anchored(long Nodes, int Height, bool Open = false);

        /// <summary>A list or map being read.</summary>
        private sealed class Level(AnchorName anchor, long nodesBefore)
        {
            public AnchorName Anchor { get; } = anchor;
            public long NodesBefore { get; } = nodesBefore;

            /// <summary>The levels inside it so far, itself not counted.</summary>
            public int Height { get; set; }
        }

        private readonly Parser _parser = new(new StringReader(yaml));
        private readonly Dictionary<AnchorName, Anchored> _anchors = new();
        private readonly Stack<Level> _open = new();
        private int _depth;
        private long _nodes;
        private long _aliased;

        public ParsingEvent? Current => _parser.Current;

        public Shape Shape => new(_depth, _nodes, _aliased);

        public bool MoveNext()
        {
            if (!_parser.MoveNext()) return false;
            Count(_parser.Current!);
            return true;
        }

        private void Count(ParsingEvent at)
        {
            switch (at)
            {
                case DocumentStart:
                    _anchors.Clear();
                    break;

                case Scalar scalar:
                    _nodes++;
                    if (!scalar.Anchor.IsEmpty) _anchors[scalar.Anchor] = new Anchored(1, 0);
                    break;

                case SequenceStart or MappingStart:
                    var anchor = ((NodeEvent)at).Anchor;
                    if (!anchor.IsEmpty) _anchors[anchor] = new Anchored(0, 0, Open: true);
                    _open.Push(new Level(anchor, _nodes));
                    _nodes++;
                    Reach(_open.Count, at);
                    break;

                case SequenceEnd or MappingEnd:
                    var closed = _open.Pop();
                    if (!closed.Anchor.IsEmpty) _anchors[closed.Anchor] = new Anchored(_nodes - closed.NodesBefore, closed.Height + 1);
                    Holds(closed.Height + 1);
                    break;

                // An alias to nothing is the deserializer's to report.
                case AnchorAlias alias when _anchors.TryGetValue(alias.Value, out var target):
                    if (target.Open) throw Refused(at, $"*{alias.Value} is inside what it stands for, so it has no end");
                    _nodes += target.Nodes;
                    _aliased += target.Nodes;
                    if (_aliased > MaxAliasedNodes) throw Refused(at, $"its aliases (such as *{alias.Value}) stand for more than {MaxAliasedNodes} values");
                    Reach(_open.Count + target.Height, at);
                    Holds(target.Height);
                    break;
            }
        }

        private void Reach(int depth, ParsingEvent at)
        {
            _depth = Math.Max(_depth, depth);
            if (depth > MaxDepth) throw Refused(at, $"it is nested too deeply (more than {MaxDepth} levels)");
        }

        private void Holds(int height)
        {
            if (_open.TryPeek(out var parent)) parent.Height = Math.Max(parent.Height, height);
        }

        private static YamlLimitException Refused(ParsingEvent at, string why) => new(at.Start, at.End, $"line {at.Start.Line}: {why}");
    }
}
