using Codex.Localization;
using Codex.Persistence;
using Codex.Runtime;
using Codex.Web.Services;

namespace Codex.Tests;

/// <summary>What "Pre-fill" puts in a session's recap: the notes in their own words, and nothing the players may not read.</summary>
public class RecapPrefillTests
{
    private static readonly ActorDocument Aldo = new() { Id = "aldo", Name = "Aldo Pell", Visibility = ActorVisibility.Known };
    private static readonly ActorDocument Lurker = new() { Id = "lurker", Name = "The Drowned One", Visibility = ActorVisibility.Hidden };

    private static DateTime At(int minute) => new(2027, 1, 1, 20, minute, 0, DateTimeKind.Utc);

    private static string Prefill(SessionDocument session, params NoteDocument[] pageNotes)
    {
        var actors = new[] { Aldo, Lurker };
        var mentions = new MentionDirectory(actors, Array.Empty<LocationDocument>(), Array.Empty<MentionItem>(), isDm: true);
        return RecapPrefill.Text(session, pageNotes, actors, mentions, Localizer.For("en"), null, when => when.AddHours(2));
    }

    [Fact]
    public void Notes_StandInTheRecapInTheirOwnWords_BetweenTheEvents()
    {
        var session = new SessionDocument
        {
            Events =
            {
                new SessionEvent { Type = "Note", Description = "A clue was added.", Timestamp = At(5) },
                new SessionEvent { Type = "Encounter", Description = "The fight began.", Timestamp = At(7) }
            },
            Notes =
            {
                new SessionNote { Text = "[[actor:aldo]] has rope burns.", Kind = NoteKind.Clue, Timestamp = At(5) },
                new SessionNote { Text = "I lick the bell.", SpeakerActorId = "aldo", Timestamp = At(9) }
            }
        };

        var lines = Prefill(session, new NoteDocument { Content = "Ask about the girl", Visibility = CommentVisibility.Public, CreatedAt = At(20) }).Split('\n');

        Assert.Equal("22:05 [Clue] @Aldo Pell has rope burns.", lines[0]);
        Assert.EndsWith("The fight began.", lines[1]);
        Assert.Equal("22:09 Aldo Pell: \"I lick the bell.\"", lines[2]);
        Assert.Equal("22:20 [Note] Ask about the girl", lines[3]);
        Assert.Equal(4, lines.Length);
    }

    [Fact]
    public void WhatPlayersMayNotRead_StaysOut()
    {
        var session = new SessionDocument
        {
            Notes =
            {
                new SessionNote { Text = "He rang it himself", IsSecret = true, Timestamp = At(1) },
                new SessionNote { Text = "The bell rang.\n:::dm\nHe is the killer\n:::", Timestamp = At(2) },
                new SessionNote { Text = ":::dm\nOnly for me\n:::", Timestamp = At(3) },
                new SessionNote { Text = "Come closer.", SpeakerActorId = "lurker", Timestamp = At(4) }
            }
        };

        var text = Prefill(session, new NoteDocument { Content = "My private theory", Visibility = CommentVisibility.Private, CreatedAt = At(5) });

        Assert.Equal("22:02 [Note] The bell rang.\n22:04 Someone: \"Come closer.\"", text);
    }
}
