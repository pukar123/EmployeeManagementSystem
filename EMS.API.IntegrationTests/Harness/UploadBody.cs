using System.Net.Http.Headers;

namespace EMS.API.IntegrationTests.Harness;

/// <summary>
/// A <c>multipart/form-data</c> upload for an access case (B26), in the same shape the web client sends: text form
/// fields and one or more file parts. Pass it as the <c>body</c> of <c>Case(...)</c> or
/// <c>ExpectStatusAsync(...)</c> in place of a JSON body.
/// It is plain data: the request content is built fresh for every send (<see cref="ToContent"/>), because
/// <see cref="HttpRequestMessage"/> disposes its content after use. One upload can be sent many times.
/// </summary>
public sealed class UploadBody
{
    public UploadBody(IEnumerable<UploadFilePart> files, IEnumerable<(string Name, string Value)>? fields = null)
    {
        Files = files.ToArray();
        Fields = fields?.ToArray() ?? [];

        if (Files.Count == 0)
            throw new ArgumentException("An upload needs at least one file part.", nameof(files));
    }

    /// <summary>Text form fields, sent in this order before the files.</summary>
    public IReadOnlyList<(string Name, string Value)> Fields { get; }

    /// <summary>File parts, sent in this order after the fields.</summary>
    public IReadOnlyList<UploadFilePart> Files { get; }

    /// <summary>The file names, joined for failure messages and test names, e.g. "b26-01 contract.pdf".</summary>
    public string FileNames => string.Join(", ", Files.Select(f => f.FileName));

    /// <summary>One PDF (<see cref="UploadFilePart.Pdf"/>) in the "file" field, with the given text fields.</summary>
    public static UploadBody Pdf(string fileName, string marker, params (string Name, string Value)[] fields)
        => new([UploadFilePart.Pdf(fileName, marker)], fields);

    /// <summary>Builds new request content for one send. The caller (the request) owns and disposes it.</summary>
    public MultipartFormDataContent ToContent()
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, value) in Fields)
            form.Add(new StringContent(value), name);

        foreach (var file in Files)
        {
            var part = new ByteArrayContent(file.Bytes);
            part.Headers.ContentType = new MediaTypeHeaderValue(file.ContentType);
            form.Add(part, file.FieldName, file.FileName);
        }

        return form;
    }

    public override string ToString() => $"upload {FileNames}";
}
