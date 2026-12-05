using VideoService.Core;

namespace VideoService.Application.Processing;

/// <summary>
/// Describes a rendition whose playlist and segments passed output validation.
/// </summary>
/// <remarks>
/// PlaylistKey refers to the intended final output prefix even while validation reads from the private
/// work directory. The caller moves files before committing publication.
/// </remarks>
/// <param name="Spec">The output plan whose dimensions and streams were verified.</param>
/// <param name="PlaylistKey">The intended final relative key of the variant playlist.</param>
/// <param name="OutputBytes">The combined byte size of its generated segments.</param>
public sealed record EncodedRendition(RenditionSpec Spec, string PlaylistKey, long OutputBytes);

