using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;

namespace CK.Packaging.Abstractions;

/// <summary>
/// The name of the configuration file of a CK solution: the central one at the root of its repository (the one whose
/// <see cref="ConfiguratorKey"/> CKli reads), the ones of its deployments and the ones that CK.AppBuilder generates.
/// It is Json with comments: the CK configurator edits these comments. This is a contract: the tools use these names,
/// never their own copies.
/// <list type="bullet">
///   <item>The file is <see cref="FileName"/>. <see cref="FallbackFileName"/>, its former name, is read when there is
///   no <see cref="FileName"/>.</item>
///   <item>A writer moves it: a tool that rewrites a <see cref="FallbackFileName"/> writes a <see cref="FileName"/>
///   and deletes the former one (see <see cref="Write"/>). Nothing else moves an existing file.</item>
///   <item>Both files in the same folder is an error: which one is right is unknown.</item>
/// </list>
/// </summary>
public static class CKonfFile
{
    /// <summary>
    /// The name of the file: "ckonf.jsonc".
    /// </summary>
    public const string FileName = "ckonf.jsonc";

    /// <summary>
    /// The former name of the file, read when there is no <see cref="FileName"/>: "ckonf.json".
    /// </summary>
    public const string FallbackFileName = "ckonf.json";

    /// <summary>
    /// Resolves the file name among a set of names (the entries of a git tree for instance).
    /// </summary>
    /// <param name="exists">Gets whether a file name exists.</param>
    /// <param name="fileName">
    /// The <see cref="FileName"/> or the <see cref="FallbackFileName"/>. Null when there is none or when both exist.
    /// </param>
    /// <param name="error">The error when both exist: it names the two files.</param>
    /// <returns>False when both files exist, true otherwise (even when there is none).</returns>
    public static bool TryResolve( Func<string, bool> exists, out string? fileName, [NotNullWhen( false )] out string? error )
    {
        ArgumentNullException.ThrowIfNull( exists );
        return Resolve( exists( FileName ), exists( FallbackFileName ), FileName, FallbackFileName, out fileName, out error );
    }

    /// <summary>
    /// Finds the file in a folder.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <param name="filePath">
    /// The full path of the <see cref="FileName"/> or of the <see cref="FallbackFileName"/>. Null when there is none or
    /// when both exist.
    /// </param>
    /// <param name="error">The error when both exist: it names the two files.</param>
    /// <returns>False when both files exist, true otherwise (even when there is none).</returns>
    public static bool TryFind( string folder, out string? filePath, [NotNullWhen( false )] out string? error )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace( folder );
        var file = Path.Combine( folder, FileName );
        var fallback = Path.Combine( folder, FallbackFileName );
        return Resolve( File.Exists( file ), File.Exists( fallback ), file, fallback, out filePath, out error );
    }

    /// <summary>
    /// Writes the <see cref="FileName"/> of a folder and deletes its <see cref="FallbackFileName"/> if it exists: a
    /// writer moves the file. The content must have been read with <see cref="TryFind"/> (or <see cref="TryResolve"/>),
    /// that refuses a folder that contains both files.
    /// </summary>
    /// <param name="folder">The folder. It must exist.</param>
    /// <param name="utf8">The content.</param>
    /// <returns>The full path of the written <see cref="FileName"/>.</returns>
    public static string Write( string folder, ReadOnlySpan<byte> utf8 )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace( folder );
        var file = Path.Combine( folder, FileName );
        using( var f = new FileStream( file, FileMode.Create, FileAccess.Write, FileShare.None ) )
        {
            f.Write( utf8 );
        }
        File.Delete( Path.Combine( folder, FallbackFileName ) );
        return file;
    }

    static bool Resolve( bool hasFile, bool hasFallback, string file, string fallback, out string? result, [NotNullWhen( false )] out string? error )
    {
        if( hasFile && hasFallback )
        {
            result = null;
            error = $"Both '{file}' and '{fallback}' exist: which one is right is unknown. '{FallbackFileName}' is the former name of '{FileName}': one of them must be removed.";
            return false;
        }
        result = hasFile ? file : hasFallback ? fallback : null;
        error = null;
        return true;
    }
}
