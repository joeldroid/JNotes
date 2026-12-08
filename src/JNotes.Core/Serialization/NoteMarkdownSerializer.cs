using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.EventEmitters;
using YamlDotNet.Serialization.NamingConventions;

namespace JNotes.Core.Serialization;

/// <inheritdoc cref="INoteMarkdownSerializer"/>
public sealed class NoteMarkdownSerializer : INoteMarkdownSerializer
{
    private readonly IDeserializer _yamlDeserializer = new DeserializerBuilder()
        .WithNamingConvention(LowerCaseNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    private readonly ISerializer _yamlSerializer = new SerializerBuilder()
        .WithNamingConvention(LowerCaseNamingConvention.Instance)
        .WithEventEmitter(next => new QuoteNullSpellings(next))
        .Build();

    public Note Deserialize(string fileContent)
    {
        var (yamlText, body) = FrontMatterSplitter.Split(fileContent);

        NoteFrontMatter? frontMatter;
        try
        {
            frontMatter = _yamlDeserializer.Deserialize<NoteFrontMatter>(yamlText);
        }
        catch (YamlException ex)
        {
            throw new NoteParseException($"Failed to parse note front matter: {ex.Message}", ex);
        }

        if (frontMatter is null)
        {
            throw new NoteParseException("Note front matter is empty.");
        }

        return new Note
        {
            Id = frontMatter.Id,
            // A hand-written "title:", "tags:" or "- ~" is YAML's null, which the rest of the app never expects.
            Title = frontMatter.Title ?? string.Empty,
            Tags = (frontMatter.Tags ?? []).Where(tag => tag is not null).ToList().AsReadOnly(),
            CreatedAt = new DateTimeOffset(DateTime.SpecifyKind(frontMatter.Created, DateTimeKind.Utc)),
            UpdatedAt = new DateTimeOffset(DateTime.SpecifyKind(frontMatter.Updated, DateTimeKind.Utc)),
            Body = body,
        };
    }

    public string Serialize(Note note)
    {
        var frontMatter = new NoteFrontMatter
        {
            Id = note.Id,
            Title = note.Title,
            Type = "text",
            Tags = note.Tags.ToList(),
            Created = note.CreatedAt.UtcDateTime,
            Updated = note.UpdatedAt.UtcDateTime,
        };

        var yamlText = _yamlSerializer.Serialize(frontMatter);
        return FrontMatterSplitter.Join(yamlText, note.Body);
    }

    /// <summary>
    /// Quotes the strings YAML would otherwise read back as "no value", so a title or tag typed as <c>null</c> or <c>~</c> survives.
    /// Only those are touched, so every other file is written byte for byte as before.
    /// </summary>
    private sealed class QuoteNullSpellings(IEventEmitter next) : ChainedEventEmitter(next)
    {
        public override void Emit(ScalarEventInfo eventInfo, IEmitter emitter)
        {
            if (eventInfo.Source.Value is "null" or "Null" or "NULL" or "~")
            {
                eventInfo.Style = ScalarStyle.SingleQuoted;
            }

            base.Emit(eventInfo, emitter);
        }
    }
}
