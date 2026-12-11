using CK.Core;
using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;

namespace CK.Packaging.Abstractions;

/// <summary>
/// The folder layout of a CKli Stack on a machine: what CKli writes and what any other tool (the CK configurator
/// for instance) can read without CKli. This is a contract: CKli uses these names, never its own copies.
/// <code>
/// {StackRoot}/                       the root folder of the Stack (its repositories are below)
///   .PublicStack/ or .PrivateStack/  the Stack repository (see <see cref="FindStackRepositoryFolder"/>)
///     {StackName}.xml                the default World's definition file
///     Published/                     the published profiles of the default World (see <see cref="PublishedIndex"/>)
///     @{LTS}/                        the shared data folder of a Long Term Support World
///       {StackName}@{LTS}.xml        its definition file
///       Published/                   its published profiles
///     $Local/                        git ignored: the local data of the default World
///       NuGet/                       the local feed: the packages built and not yet published
///       LocalProfile.json            the profile of the World as it was last built locally
///       @{LTS}/                      the local data of a Long Term Support World (same content)
/// </code>
/// Only paths are computed here: nothing is created and no git library is involved.
/// </summary>
public static class StackLayout
{
    /// <summary>
    /// The folder name of the Stack repository of a public Stack: ".PublicStack".
    /// </summary>
    public const string PublicStackFolderName = ".PublicStack";

    /// <summary>
    /// The folder name of the Stack repository of a private Stack: ".PrivateStack".
    /// </summary>
    public const string PrivateStackFolderName = ".PrivateStack";

    /// <summary>
    /// The git ignored folder of the local data in the Stack repository: "$Local".
    /// </summary>
    public const string LocalFolderName = "$Local";

    /// <summary>
    /// The folder of the local NuGet feed in the local data folder of a World: "NuGet".
    /// </summary>
    public const string LocalNuGetFolderName = "NuGet";

    /// <summary>
    /// The folder of the published profiles in the shared data folder of a World: "Published".
    /// </summary>
    public const string PublishedFolderName = "Published";

    /// <summary>
    /// The file of the local profile in the local data folder of a World: "LocalProfile.json".
    /// </summary>
    public const string LocalProfileFileName = "LocalProfile.json";

    /// <summary>
    /// Gets whether a folder name is the one of a Stack repository (<see cref="PublicStackFolderName"/> or
    /// <see cref="PrivateStackFolderName"/>, case insensitive).
    /// </summary>
    /// <param name="folderName">The folder name.</param>
    /// <returns>True for a Stack repository folder name.</returns>
    public static bool IsStackRepositoryFolderName( ReadOnlySpan<char> folderName )
    {
        return folderName.Equals( PublicStackFolderName, StringComparison.OrdinalIgnoreCase )
               || folderName.Equals( PrivateStackFolderName, StringComparison.OrdinalIgnoreCase );
    }

    /// <summary>
    /// Finds the Stack repository folder of a path: the first <see cref="PublicStackFolderName"/> or
    /// <see cref="PrivateStackFolderName"/> folder found in the path itself or in one of its parents (the public one
    /// first at each level). A path inside a Stack repository folder finds it.
    /// </summary>
    /// <param name="path">The starting path (a file or a folder). Must be rooted.</param>
    /// <returns>The full path of the Stack repository folder or null when none is found.</returns>
    public static string? FindStackRepositoryFolder( string path )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace( path );
        if( !Path.IsPathRooted( path ) ) throw new ArgumentException( $"Path '{path}' must be rooted.", nameof( path ) );
        for( var dir = Path.GetFullPath( path ).TrimEnd( Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar );
             !string.IsNullOrEmpty( dir );
             dir = Path.GetDirectoryName( dir ) )
        {
            if( IsStackRepositoryFolderName( Path.GetFileName( dir ) ) && Directory.Exists( dir ) ) return dir;
            var p = Path.Combine( dir, PublicStackFolderName );
            if( Directory.Exists( p ) ) return p;
            p = Path.Combine( dir, PrivateStackFolderName );
            if( Directory.Exists( p ) ) return p;
        }
        return null;
    }

    /// <summary>
    /// Gets the root folder of a Stack: the parent of its Stack repository folder.
    /// </summary>
    /// <param name="stackRepositoryFolder">The Stack repository folder.</param>
    /// <returns>The Stack root folder.</returns>
    public static string GetStackRoot( string stackRepositoryFolder )
    {
        CheckStackRepositoryFolder( stackRepositoryFolder );
        return Path.GetDirectoryName( stackRepositoryFolder.TrimEnd( Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar ) )!;
    }

    /// <summary>
    /// Gets the shared (versioned) data folder of a World: the Stack repository folder for the default World, its
    /// "@{LTS}" sub folder for a Long Term Support World.
    /// </summary>
    /// <param name="stackRepositoryFolder">The Stack repository folder.</param>
    /// <param name="ltsName">The LTS name ("@net8") or null for the default World.</param>
    /// <returns>The folder path.</returns>
    public static string GetSharedDataFolder( string stackRepositoryFolder, string? ltsName )
    {
        CheckStackRepositoryFolder( stackRepositoryFolder );
        return Combine( stackRepositoryFolder, CheckLTSName( ltsName ) );
    }

    /// <summary>
    /// Gets the local (git ignored) data folder of a World: the "$Local" folder of the Stack repository for the
    /// default World, its "@{LTS}" sub folder for a Long Term Support World.
    /// </summary>
    /// <param name="stackRepositoryFolder">The Stack repository folder.</param>
    /// <param name="ltsName">The LTS name ("@net8") or null for the default World.</param>
    /// <returns>The folder path.</returns>
    public static string GetLocalDataFolder( string stackRepositoryFolder, string? ltsName )
    {
        CheckStackRepositoryFolder( stackRepositoryFolder );
        return Combine( Path.Combine( stackRepositoryFolder, LocalFolderName ), CheckLTSName( ltsName ) );
    }

    /// <summary>
    /// Gets the definition file of a World: "{StackName}.xml" in the Stack repository folder for the default World,
    /// "@{LTS}/{StackName}@{LTS}.xml" for a Long Term Support World.
    /// </summary>
    /// <param name="stackRepositoryFolder">The Stack repository folder.</param>
    /// <param name="world">The World name.</param>
    /// <returns>The file path.</returns>
    public static string GetDefinitionFilePath( string stackRepositoryFolder, WorldName world )
    {
        ArgumentNullException.ThrowIfNull( world );
        return Path.Combine( GetSharedDataFolder( stackRepositoryFolder, world.LTSName ), $"{world.StackName}{world.LTSName}.xml" );
    }

    /// <summary>
    /// Gets the folder of the published profiles of a World (its <see cref="PublishedIndex.IndexFileName"/> and
    /// the profile files, see <see cref="PublishedProfile.GetProfilePath"/>).
    /// </summary>
    /// <param name="stackRepositoryFolder">The Stack repository folder.</param>
    /// <param name="ltsName">The LTS name ("@net8") or null for the default World.</param>
    /// <returns>The folder path.</returns>
    public static string GetPublishedFolder( string stackRepositoryFolder, string? ltsName )
    {
        return Path.Combine( GetSharedDataFolder( stackRepositoryFolder, ltsName ), PublishedFolderName );
    }

    /// <summary>
    /// Gets the local NuGet feed of a World: the packages that CKli has built and not yet published.
    /// </summary>
    /// <param name="stackRepositoryFolder">The Stack repository folder.</param>
    /// <param name="ltsName">The LTS name ("@net8") or null for the default World.</param>
    /// <returns>The folder path.</returns>
    public static string GetLocalNuGetFeed( string stackRepositoryFolder, string? ltsName )
    {
        return Path.Combine( GetLocalDataFolder( stackRepositoryFolder, ltsName ), LocalNuGetFolderName );
    }

    /// <summary>
    /// Gets the local profile file of a World: the profile of the World as it was last built locally.
    /// </summary>
    /// <param name="stackRepositoryFolder">The Stack repository folder.</param>
    /// <param name="ltsName">The LTS name ("@net8") or null for the default World.</param>
    /// <returns>The file path.</returns>
    public static string GetLocalProfilePath( string stackRepositoryFolder, string? ltsName )
    {
        return Path.Combine( GetLocalDataFolder( stackRepositoryFolder, ltsName ), LocalProfileFileName );
    }

    /// <summary>
    /// Tries to read the url of the "origin" remote of a Stack repository from its ".git/config" file: this
    /// identifies the Stack (see <see cref="PublishedProfile.StackUrl"/>) without a git library.
    /// </summary>
    /// <param name="stackRepositoryFolder">The Stack repository folder.</param>
    /// <param name="url">The absolute url on success.</param>
    /// <returns>True on success, false when the file can't be read or has no absolute "origin" url.</returns>
    public static bool TryReadStackUrl( string stackRepositoryFolder, [NotNullWhen( true )] out Uri? url )
    {
        CheckStackRepositoryFolder( stackRepositoryFolder );
        url = null;
        string[] lines;
        try
        {
            lines = File.ReadAllLines( Path.Combine( stackRepositoryFolder, ".git", "config" ) );
        }
        catch( IOException ) { return false; }
        catch( UnauthorizedAccessException ) { return false; }
        bool inOrigin = false;
        foreach( var raw in lines )
        {
            var line = raw.Trim();
            if( line.StartsWith( '[' ) )
            {
                inOrigin = line.Replace( " ", "" ).Equals( "[remote\"origin\"]", StringComparison.Ordinal );
                continue;
            }
            if( !inOrigin ) continue;
            int eq = line.IndexOf( '=' );
            if( eq > 0 && line.AsSpan( 0, eq ).Trim().Equals( "url", StringComparison.OrdinalIgnoreCase ) )
            {
                return Uri.TryCreate( line.Substring( eq + 1 ).Trim(), UriKind.Absolute, out url );
            }
        }
        return false;
    }

    static void CheckStackRepositoryFolder( string stackRepositoryFolder )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace( stackRepositoryFolder );
        if( !IsStackRepositoryFolderName( Path.GetFileName( stackRepositoryFolder.TrimEnd( Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar ) ) ) )
        {
            throw new ArgumentException( $"'{stackRepositoryFolder}' must end with '{PublicStackFolderName}' or '{PrivateStackFolderName}'.", nameof( stackRepositoryFolder ) );
        }
    }

    static string? CheckLTSName( string? ltsName )
    {
        if( ltsName != null && !WorldName.IsValidLTSName( ltsName ) ) throw new ArgumentException( $"Invalid LTS name '{ltsName}'.", nameof( ltsName ) );
        return ltsName;
    }

    static string Combine( string folder, string? ltsName ) => ltsName == null ? folder : Path.Combine( folder, ltsName );
}
