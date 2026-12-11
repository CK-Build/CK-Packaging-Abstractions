using CK.Core;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.IO;

namespace CK.Packaging.Abstractions;

/// <summary>
/// Immutable set of package instances that have been produced by a CKli world and are coherent: their dependencies
/// are homogeneous, no discrepancy exists among them.
/// <para>
/// Note that the coherency can be only a shallow one. deeper, transitive, dependencies are not guaranteed to be aligned.
/// </para>
/// <para>
/// A profile carries at most one version of a package identifier: this is checked by the constructor, for
/// its <see cref="ProducedPackages"/> as well as for its <see cref="DirectDependencies"/>.
/// </para>
/// <para>
/// Beyond what its repositories produce, a profile can also describe what they consume: the
/// <see cref="DirectDependencies"/> are the external packages they reference and the
/// <see cref="TransitiveDependencies"/> are what a restore brings beyond those. Both are optional - an
/// empty <see cref="TransitiveDependencies"/> says nothing about the transitive packages, not that there
/// are none.
/// </para>
/// </summary>
public sealed partial class PublishedProfile
{
    readonly Uri _stackUrl;
    readonly WorldName _world;
    readonly TimeVersion _version;
    readonly ImmutableArray<Repository> _repositories;
    readonly Dictionary<string, PackageInstance> _producedPackages;
    readonly ImmutableArray<PackageInstance> _directDependencies;
    readonly TransitiveDependencies _transitiveDependencies;
    readonly ImmutableArray<PublishedFeed> _feeds;
    readonly ImmutableArray<UpstreamProfile> _upstreams;
    readonly ImmutableArray<string> _tombstones;
    readonly ImmutableArray<PackageInstance> _retired;
    readonly Dictionary<string, PackageInstance> _retiredIndex;
    readonly bool _isDeprecated;
    string? _toString;

    /// <summary>
    /// Initializes a new profile.
    /// <para>
    /// The <paramref name="repositories"/> are sorted by their <see cref="RepositoryKey.Url"/>: a profile
    /// is always in a canonical form, whatever the order in which its repositories have been discovered.
    /// The <paramref name="directDependencies"/> are sorted the same way, by
    /// <see cref="PackageInstance.PackageId"/>.
    /// </para>
    /// </summary>
    /// <param name="stackUrl">The stack repository url. Must be absolute.</param>
    /// <param name="world">The world name.</param>
    /// <param name="version">The profile version.</param>
    /// <param name="repositories">
    /// The repositories. Must not be default, must not contain the same <see cref="RepositoryKey.Url"/>
    /// or <see cref="RepositoryKey.Id"/> twice and no package identifier can appear in more than one of them.
    /// </param>
    /// <param name="directDependencies">
    /// The packages consumed by at least one repository, minus the produced ones. Must not contain the same
    /// <see cref="PackageInstance.PackageId"/> twice nor any identifier of <see cref="ProducedPackages"/>.
    /// Defaults to empty.
    /// </param>
    /// <param name="transitiveDependencies">
    /// What a restore brings beyond the <paramref name="directDependencies"/>. Its
    /// <see cref="TransitiveDependencies.Regular"/> must share no identifier with the
    /// <paramref name="directDependencies"/> nor with <see cref="ProducedPackages"/>, each of its
    /// <see cref="TransitiveDependencies.Ambiguous"/> must agree with its own
    /// <see cref="AmbiguousDependency.ResolvedFrom"/>, and every repository a
    /// <see cref="VersionResolution"/> names must be one of the <paramref name="repositories"/>.
    /// Defaults to <see cref="Abstractions.TransitiveDependencies.Empty"/>.
    /// </param>
    /// <param name="isDeprecated">Whether this profile is deprecated.</param>
    /// <param name="feeds">
    /// The World's NuGet feeds when this profile is written, in their configuration order. Must not contain
    /// the same <see cref="PublishedFeed.Name"/> twice (case insensitive). Defaults to empty.
    /// </param>
    /// <param name="upstreams">
    /// The profiles of the World References this profile was aligned on. Must not contain two profiles of the
    /// same World (see <see cref="UpstreamProfile.IsSameWorld(UpstreamProfile)"/>) nor one of this profile's
    /// own World. Defaults to empty.
    /// </param>
    /// <param name="tombstones">
    /// The identifiers of the <see cref="ProducedPackages"/> that are tombstones. Must not contain the same identifier
    /// twice (case insensitive). Defaults to empty.
    /// </param>
    /// <param name="retired">
    /// The packages retired by this World, each in its tombstone version. Must not contain the same identifier twice,
    /// must contain every <paramref name="tombstones"/> in its produced version, and a retired package that is produced
    /// must be one of the <paramref name="tombstones"/>. Defaults to empty.
    /// </param>
    public PublishedProfile( Uri stackUrl,
                             WorldName world,
                             TimeVersion version,
                             ImmutableArray<Repository> repositories,
                             ImmutableArray<PackageInstance> directDependencies = default,
                             TransitiveDependencies? transitiveDependencies = null,
                             bool isDeprecated = false,
                             ImmutableArray<PublishedFeed> feeds = default,
                             ImmutableArray<UpstreamProfile> upstreams = default,
                             ImmutableArray<string> tombstones = default,
                             ImmutableArray<PackageInstance> retired = default )
    {
        ArgumentNullException.ThrowIfNull( stackUrl );
        ArgumentNullException.ThrowIfNull( world );
        ArgumentNullException.ThrowIfNull( version );
        if( !stackUrl.IsAbsoluteUri )
        {
            throw new ArgumentException( $"Stack url must be absolute: '{stackUrl}'.", nameof( stackUrl ) );
        }
        if( repositories.IsDefault )
        {
            throw new ArgumentException( "Repositories must be initialized.", nameof( repositories ) );
        }
        _repositories = repositories.Sort( static ( r1, r2 ) => r1 is null
                                                                    ? (r2 is null ? 0 : -1)
                                                                    : r2 is null
                                                                        ? 1
                                                                        : string.CompareOrdinal( r1.Key.Url.AbsoluteUri,
                                                                                                 r2.Key.Url.AbsoluteUri ) );
        _producedPackages = CreatePackageIndex( _repositories, out var repositoryIds );
        _directDependencies = CreateDirectDependencies( directDependencies, _producedPackages, out var directIndex );
        _transitiveDependencies = transitiveDependencies ?? TransitiveDependencies.Empty;
        CheckTransitiveDependencies( _transitiveDependencies, directIndex, _producedPackages, repositoryIds );
        _feeds = CheckFeeds( feeds );
        _upstreams = CheckUpstreams( upstreams, stackUrl, world );
        _tombstones = CheckTombstones( tombstones, _producedPackages );
        _retired = CheckRetired( retired, _tombstones, _producedPackages, out _retiredIndex );
        _stackUrl = stackUrl;
        _world = world;
        _version = version;
        _isDeprecated = isDeprecated;
    }

    // Copy constructor used by the updaters: the repositories, the package index and the dependencies
    // are shared.
    PublishedProfile( PublishedProfile o, bool isDeprecated )
    {
        _stackUrl = o._stackUrl;
        _world = o._world;
        _version = o._version;
        _repositories = o._repositories;
        _producedPackages = o._producedPackages;
        _directDependencies = o._directDependencies;
        _transitiveDependencies = o._transitiveDependencies;
        _feeds = o._feeds;
        _upstreams = o._upstreams;
        _tombstones = o._tombstones;
        _retired = o._retired;
        _retiredIndex = o._retiredIndex;
        _isDeprecated = isDeprecated;
        _toString = o._toString;
    }

    // The feeds keep their order (the World's configuration order is the order a reader should try them in):
    // only the null and duplicate names are rejected. A feed name is a nuget.config source key, which NuGet
    // compares case insensitively.
    static ImmutableArray<PublishedFeed> CheckFeeds( ImmutableArray<PublishedFeed> feeds )
    {
        // A default array is an empty one: a profile written before the feeds existed carries none.
        if( feeds.IsDefault ) return [];
        var names = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
        for( int i = 0; i < feeds.Length; ++i )
        {
            var f = feeds[i];
            if( f is null )
            {
                throw new ArgumentException( $"Null feed at index {i}.", nameof( feeds ) );
            }
            if( !names.Add( f.Name ) )
            {
                throw new ArgumentException( $"Feed name '{f.Name}' appears more than once in the profile.", nameof( feeds ) );
            }
        }
        return feeds;
    }

    // The upstreams keep their order (the World References' order). A World is aligned on at most one profile of
    // another World, and never on one of its own.
    static ImmutableArray<UpstreamProfile> CheckUpstreams( ImmutableArray<UpstreamProfile> upstreams, Uri stackUrl, WorldName world )
    {
        // A default array is an empty one: a profile written before the upstreams existed carries none.
        if( upstreams.IsDefault ) return [];
        for( int i = 0; i < upstreams.Length; ++i )
        {
            var u = upstreams[i];
            if( u is null )
            {
                throw new ArgumentException( $"Null upstream profile at index {i}.", nameof( upstreams ) );
            }
            if( u.IsSameWorld( stackUrl, world ) )
            {
                throw new ArgumentException( $"Upstream profile '{u}' is a profile of this profile's own World.", nameof( upstreams ) );
            }
            for( int j = 0; j < i; ++j )
            {
                if( upstreams[j].IsSameWorld( u ) )
                {
                    throw new ArgumentException( $"Upstream profiles '{upstreams[j]}' and '{u}' are profiles of the same World "
                                                 + $"('{u.StackUrl}').",
                                                 nameof( upstreams ) );
                }
            }
        }
        return upstreams;
    }

    // The tombstones are sorted (case insensitive): a profile is in a canonical form.
    static ImmutableArray<string> CheckTombstones( ImmutableArray<string> tombstones,
                                                   Dictionary<string, PackageInstance> produced )
    {
        // A default array is an empty one: a profile written before the tombstones existed carries none.
        if( tombstones.IsDefault ) return [];
        tombstones = tombstones.Sort( StringComparer.OrdinalIgnoreCase );
        for( int i = 0; i < tombstones.Length; ++i )
        {
            var t = tombstones[i];
            if( string.IsNullOrWhiteSpace( t ) )
            {
                throw new ArgumentException( $"Null or empty tombstone at index {i}.", nameof( tombstones ) );
            }
            if( i > 0 && StringComparer.OrdinalIgnoreCase.Equals( tombstones[i - 1], t ) )
            {
                throw new ArgumentException( $"Tombstone '{t}' appears more than once in the profile.", nameof( tombstones ) );
            }
            if( !produced.ContainsKey( t ) )
            {
                throw new ArgumentException( $"Tombstone '{t}' is not a produced package of the profile.", nameof( tombstones ) );
            }
        }
        return tombstones;
    }

    // The retired packages are sorted by identifier. A tombstone is retired (in its produced version) and a produced
    // package can only be retired when it is a tombstone: a package that is produced again is no more retired.
    static ImmutableArray<PackageInstance> CheckRetired( ImmutableArray<PackageInstance> retired,
                                                         ImmutableArray<string> tombstones,
                                                         Dictionary<string, PackageInstance> produced,
                                                         out Dictionary<string, PackageInstance> index )
    {
        index = new Dictionary<string, PackageInstance>( StringComparer.OrdinalIgnoreCase );
        if( retired.IsDefault ) retired = [];
        retired = retired.Sort();
        for( int i = 0; i < retired.Length; ++i )
        {
            var p = retired[i];
            if( p is null )
            {
                throw new ArgumentException( $"Null retired package at index {i}.", nameof( retired ) );
            }
            if( !index.TryAdd( p.PackageId, p ) )
            {
                throw new ArgumentException( $"Retired package '{p.PackageId}' appears more than once in the profile: "
                                             + $"'{index[p.PackageId].Version}' and '{p.Version}'.",
                                             nameof( retired ) );
            }
            if( produced.TryGetValue( p.PackageId, out var producedPackage ) )
            {
                if( !tombstones.Contains( p.PackageId, StringComparer.OrdinalIgnoreCase ) )
                {
                    throw new ArgumentException( $"Retired package '{p}' is produced by this profile ('{producedPackage}') "
                                                 + "and is not a tombstone: a package produced again is no more retired.",
                                                 nameof( retired ) );
                }
                if( producedPackage.Version != p.Version )
                {
                    throw new ArgumentException( $"Retired package '{p}' is the tombstone '{producedPackage}' of this "
                                                 + "profile: its version must be the produced one.",
                                                 nameof( retired ) );
                }
            }
        }
        foreach( var t in tombstones )
        {
            if( !index.ContainsKey( t ) )
            {
                throw new ArgumentException( $"Tombstone '{produced[t]}' must also be a retired package.", nameof( retired ) );
            }
        }
        return retired;
    }

    // Indexes the packages of the (sorted) repositories and checks the profile's coherency. The
    // repository identifiers are collected on the way: a VersionResolution names them.
    static Dictionary<string, PackageInstance> CreatePackageIndex( ImmutableArray<Repository> repositories,
                                                                   out HashSet<RandomId> repositoryIds )
    {
        var packages = new Dictionary<string, PackageInstance>( StringComparer.OrdinalIgnoreCase );
        var ids = repositoryIds = new HashSet<RandomId>();
        Uri? previousUrl = null;
        foreach( var r in repositories )
        {
            if( r is null )
            {
                throw new ArgumentException( "Null repository.", nameof( repositories ) );
            }
            // Repositories are sorted by url: a duplicate can only be the previous one.
            if( previousUrl != null
                && string.Equals( previousUrl.AbsoluteUri, r.Key.Url.AbsoluteUri, StringComparison.Ordinal ) )
            {
                throw new ArgumentException( $"Duplicate repository url '{r.Key.Url}'.", nameof( repositories ) );
            }
            previousUrl = r.Key.Url;
            if( !ids.Add( r.Key.Id ) )
            {
                throw new ArgumentException( $"Duplicate repository identifier '{r.Key.Id}' ('{r.Key.Url}').",
                                             nameof( repositories ) );
            }
            foreach( var p in r.Packages )
            {
                if( packages.TryGetValue( p.PackageId, out var already ) )
                {
                    throw new ArgumentException( $"Package '{p.PackageId}' appears more than once in the profile: "
                                                 + $"'{already.Version}' and '{p.Version}'.",
                                                 nameof( repositories ) );
                }
                packages.Add( p.PackageId, p );
            }
        }
        return packages;
    }

    // Sorts the direct dependencies, checks their coherency and indexes them: a direct dependency is
    // consumed by at least one repository and produced by none of them.
    static ImmutableArray<PackageInstance> CreateDirectDependencies( ImmutableArray<PackageInstance> directDependencies,
                                                                     Dictionary<string, PackageInstance> produced,
                                                                     out Dictionary<string, PackageInstance> index )
    {
        index = new Dictionary<string, PackageInstance>( StringComparer.OrdinalIgnoreCase );
        // A default array is an empty one: a profile written before the dependencies existed carries none.
        if( directDependencies.IsDefault ) return [];
        // PackageInstance's comparison is by PackageId (case insensitive) then by Version: a duplicate
        // identifier can only be adjacent in the sorted array.
        directDependencies = directDependencies.Sort();
        for( int i = 0; i < directDependencies.Length; ++i )
        {
            var p = directDependencies[i];
            if( p is null )
            {
                throw new ArgumentException( $"Null direct dependency at index {i}.", nameof( directDependencies ) );
            }
            if( i > 0 && StringComparer.OrdinalIgnoreCase.Equals( directDependencies[i - 1].PackageId, p.PackageId ) )
            {
                throw new ArgumentException( $"Direct dependency '{p.PackageId}' appears more than once in the "
                                             + $"profile: '{directDependencies[i - 1].Version}' and '{p.Version}'.",
                                             nameof( directDependencies ) );
            }
            if( produced.TryGetValue( p.PackageId, out var producedPackage ) )
            {
                throw new ArgumentException( $"Direct dependency '{p}' is produced by this profile "
                                             + $"('{producedPackage}'): the direct dependencies are the consumed "
                                             + "packages minus the produced ones.",
                                             nameof( directDependencies ) );
            }
            index.Add( p.PackageId, p );
        }
        return directDependencies;
    }

    // Checks the transitive dependencies against the two anchors they can name, and every repository
    // their resolutions name against the profile's own repositories.
    static void CheckTransitiveDependencies( TransitiveDependencies transitiveDependencies,
                                             Dictionary<string, PackageInstance> direct,
                                             Dictionary<string, PackageInstance> produced,
                                             HashSet<RandomId> repositoryIds )
    {
        foreach( var p in transitiveDependencies.Regular )
        {
            if( produced.TryGetValue( p.PackageId, out var anchor ) )
            {
                throw new ArgumentException( $"Regular transitive dependency '{p}' is produced by this profile "
                                             + $"('{anchor}'): a produced identifier can only appear in the closure "
                                             + "as an ambiguity anchored on ProducedPackages.",
                                             nameof( transitiveDependencies ) );
            }
            if( direct.TryGetValue( p.PackageId, out anchor ) )
            {
                throw new ArgumentException( $"Regular transitive dependency '{p}' is a direct dependency "
                                             + $"('{anchor}'): a direct identifier can only appear in the closure "
                                             + "as an ambiguity anchored on DirectDependencies.",
                                             nameof( transitiveDependencies ) );
            }
        }
        foreach( var a in transitiveDependencies.Ambiguous )
        {
            switch( a.ResolvedFrom )
            {
                case VersionSource.DirectDependencies:
                    CheckAnchor( a, direct, "DirectDependencies" );
                    break;
                case VersionSource.ProducedPackages:
                    CheckAnchor( a, produced, "ProducedPackages" );
                    break;
                default:
                    CheckNoAnchor( a, direct, "a direct dependency", "DirectDependencies" );
                    CheckNoAnchor( a, produced, "produced by this profile", "ProducedPackages" );
                    break;
            }
            // A resolution is an observation made by one of this profile's repositories: an identifier
            // that names none of them cannot be joined back to anything.
            foreach( var res in a.Resolutions )
            {
                foreach( var id in res.Repositories )
                {
                    if( !repositoryIds.Contains( id ) )
                    {
                        throw new ArgumentException( $"Ambiguous dependency '{a}' is resolved by the repository "
                                                     + $"'{id}' which is not one of this profile's repositories.",
                                                     nameof( transitiveDependencies ) );
                    }
                }
            }
        }

        // These two are not static: they close over the constructor's parameter name.
        void CheckAnchor( AmbiguousDependency a, Dictionary<string, PackageInstance> anchors, string source )
        {
            if( !anchors.TryGetValue( a.PackageId, out var anchor ) )
            {
                throw new ArgumentException( $"Ambiguous dependency '{a}' is resolved from {source} but no entry of "
                                             + $"{source} has this identifier.",
                                             nameof( transitiveDependencies ) );
            }
            if( anchor.Version != a.Version )
            {
                throw new ArgumentException( $"Ambiguous dependency '{a}' is resolved from {source} but the entry "
                                             + $"of {source} is '{anchor}'.",
                                             nameof( transitiveDependencies ) );
            }
        }

        void CheckNoAnchor( AmbiguousDependency a,
                            Dictionary<string, PackageInstance> anchors,
                            string what,
                            string source )
        {
            if( anchors.TryGetValue( a.PackageId, out var anchor ) )
            {
                throw new ArgumentException( $"Ambiguous dependency '{a}' is resolved from its own resolutions but "
                                             + $"'{anchor}' is {what}: it must be resolved from {source}.",
                                             nameof( transitiveDependencies ) );
            }
        }
    }

    /// <summary>
    /// Gets the url of the stack repository (ends with "-Stack").
    /// </summary>
    public Uri StackUrl => _stackUrl;

    /// <summary>
    /// Gets the world name.
    /// </summary>
    public WorldName World => _world;

    /// <summary>
    /// Gets whether this profile is deprecated: at least one package has been deprecated.
    /// </summary>
    public bool IsDeprecated => _isDeprecated;

    /// <summary>
    /// Gets the version: the publication's own, not a package version.
    /// </summary>
    public TimeVersion Version => _version;

    /// <summary>
    /// Gets the repositories, ordered by their <see cref="RepositoryKey.Url"/>.
    /// </summary>
    public ImmutableArray<Repository> Repositories => _repositories;

    /// <summary>
    /// Gets all the packages produced by the <see cref="Repositories"/> indexed by their
    /// <see cref="PackageInstance.PackageId"/> (case insensitive).
    /// </summary>
    public IReadOnlyDictionary<string, PackageInstance> ProducedPackages => _producedPackages;

    /// <summary>
    /// Gets the packages consumed by at least one <see cref="Repositories"/> that none of them produces,
    /// ordered by <see cref="PackageInstance.PackageId"/> (case insensitive). Empty when this profile
    /// carries no dependency information.
    /// </summary>
    public ImmutableArray<PackageInstance> DirectDependencies => _directDependencies;

    /// <summary>
    /// Gets what a restore of this profile's packages brings beyond the <see cref="DirectDependencies"/>.
    /// Never null: it is <see cref="Abstractions.TransitiveDependencies.Empty"/> when this profile carries
    /// no dependency information.
    /// </summary>
    public TransitiveDependencies TransitiveDependencies => _transitiveDependencies;

    /// <summary>
    /// Gets the World's NuGet feeds when this profile was written, in their configuration order: where its
    /// packages can be obtained. Empty for a profile written before the feeds were recorded: this means
    /// "unknown", not "none".
    /// </summary>
    public ImmutableArray<PublishedFeed> Feeds => _feeds;

    /// <summary>
    /// Gets the profiles of the World References (the upstream Worlds) this profile was aligned on: the packages
    /// its repositories consume from such an upstream World are the ones that upstream profile produces. They are
    /// in the World References' order.
    /// <para>
    /// Empty for a profile written before the upstreams were recorded, or whose World has no reference it was
    /// verified to be aligned on: this means "unknown", not "none".
    /// </para>
    /// </summary>
    public ImmutableArray<UpstreamProfile> Upstreams => _upstreams;

    /// <summary>
    /// Gets the identifiers of the <see cref="ProducedPackages"/> that are tombstones (ordered, case insensitive): the
    /// package published by a retired project, only to tell its consumers that it is retired (its build fails with
    /// the migration message). A consumer should never choose one.
    /// <para>
    /// A tombstone is published once: the next profiles don't produce it any more, they list it in
    /// <see cref="Retired"/>. Empty for a profile written before the tombstones were recorded.
    /// </para>
    /// </summary>
    public ImmutableArray<string> Tombstones => _tombstones;

    /// <summary>
    /// Gets whether a produced package is a tombstone (see <see cref="Tombstones"/>).
    /// </summary>
    /// <param name="packageId">The package identifier.</param>
    /// <returns>True if the package is produced by this profile as a tombstone.</returns>
    public bool IsTombstone( string packageId )
    {
        ArgumentNullException.ThrowIfNull( packageId );
        return _retiredIndex.TryGetValue( packageId, out _ ) && _producedPackages.ContainsKey( packageId );
    }

    /// <summary>
    /// Gets the packages retired by this World, each in its tombstone version, ordered by identifier. A consumer
    /// knows from any profile after the tombstone's own that a package that is not produced any more has been
    /// retired, and where its tombstone (whose message names the replacement) is.
    /// <para>
    /// The <see cref="Tombstones"/> of this profile are retired. A retired package that is produced again leaves
    /// this list. Empty for a profile written before the retired packages were recorded.
    /// </para>
    /// </summary>
    public ImmutableArray<PackageInstance> Retired => _retired;

    /// <summary>
    /// Gets the tombstone of a retired package (see <see cref="Retired"/>).
    /// </summary>
    /// <param name="packageId">The package identifier.</param>
    /// <param name="tombstone">The tombstone (the package in its tombstone version).</param>
    /// <returns>True if the package is retired.</returns>
    public bool TryGetRetired( string packageId, [NotNullWhen( true )] out PackageInstance? tombstone )
    {
        ArgumentNullException.ThrowIfNull( packageId );
        return _retiredIndex.TryGetValue( packageId, out tombstone );
    }

    /// <summary>
    /// Gets the <see cref="Feeds"/> to which the publisher pushes a package version (see
    /// <see cref="PublishedFeed.IsPushTargetOf(SVersion)"/>), in their configuration order. This is where a
    /// <see cref="ProducedPackages"/> instance is expected to be found.
    /// </summary>
    /// <param name="version">The package version.</param>
    /// <returns>The feeds that receive this version (possibly none).</returns>
    public IEnumerable<PublishedFeed> GetPushTargets( SVersion version )
    {
        ArgumentNullException.ThrowIfNull( version );
        foreach( var f in _feeds )
        {
            if( f.IsPushTargetOf( version ) ) yield return f;
        }
    }

    /// <summary>
    /// Gets whether this profile carries the versions of a set of package references (typically the ones of a
    /// solution): every reference to a package of the World is produced by this profile in its referenced version.
    /// The other references (the third-party packages) are ignored.
    /// <para>
    /// The packages of the World are given: a profile only knows what it produces, not what the other profiles of its
    /// World produce (a package that this profile doesn't produce any more is still a package of the World). See
    /// <see cref="PublishedIndex.GetCandidates(IEnumerable{PackageInstance})"/> to choose the profiles to consider.
    /// </para>
    /// </summary>
    /// <param name="references">The package references.</param>
    /// <param name="worldPackages">The identifiers of the packages of the World (case insensitive).</param>
    /// <returns>True when this profile carries the versions.</returns>
    public bool Carries( IEnumerable<PackageInstance> references, IReadOnlySet<string> worldPackages )
    {
        ArgumentNullException.ThrowIfNull( references );
        ArgumentNullException.ThrowIfNull( worldPackages );
        foreach( var r in references )
        {
            if( !worldPackages.Contains( r.PackageId ) ) continue;
            if( !_producedPackages.TryGetValue( r.PackageId, out var p ) || !p.Version.Equals( r.Version ) ) return false;
        }
        return true;
    }

    /// <summary>
    /// Updater that transitions <see cref="IsDeprecated"/> to true.
    /// </summary>
    /// <returns>This profile or a new one.</returns>
    public PublishedProfile Deprecate() => _isDeprecated
                                                ? this
                                                : new PublishedProfile( this, true );

    /// <summary>
    /// Updater that <see cref="Deprecate()"/> this profile if the package appears in <see cref="ProducedPackages"/>.
    /// </summary>
    /// <param name="packageId">The deprecated package identifier.</param>
    /// <param name="version">The deprecated package version.</param>
    /// <returns>This profile or a new one.</returns>
    public PublishedProfile OnDeprecatedPackage( string packageId, SVersion version )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace( packageId );
        ArgumentNullException.ThrowIfNull( version );
        return _isDeprecated || !_producedPackages.TryGetValue( packageId, out var p ) || p.Version != version
                ? this
                : Deprecate();
    }

    /// <summary>
    /// Overridden to return the <see cref="World"/> and <see cref="Version"/>.
    /// </summary>
    /// <returns>A readable string.</returns>
    public override string ToString() => _toString ??= $"{_world.FullName}/v{_version}";

    /// <summary>
    /// Gets a path that identifies or locates a profile representation of a version.
    /// </summary>
    /// <param name="version">The version.</param>
    /// <param name="prefix">Optional prefix. Typically ends with <paramref name="directorySeparator"/>.</param>
    /// <param name="suffix">Optional suffix. Typically an extension (".json").</param>
    /// <param name="directorySeparator">Directory separator to use.</param>
    /// <returns>The associated path.</returns>
    public static string GetProfilePath( TimeVersion version, ReadOnlySpan<char> prefix = default, ReadOnlySpan<char> suffix = default, char directorySeparator = '/' )
    {
        ArgumentNullException.ThrowIfNull( version );
        var branchName = version.BranchName;
        // BranchName is the empty string for stable versions (and their CI builds) and can
        // contain a '/' for exploratory versions ("explo/{name}").
        return branchName.Length == 0
                ? $"{prefix}v{version}{suffix}"
                : $"{prefix}{branchName.Replace( '/', directorySeparator )}{directorySeparator}v{version}{suffix}";
    }

    /// <summary>
    /// Gets the path of a profile written before the <see cref="TimeVersion"/>: its file is named after the
    /// "Year.DayOfYear.Number" legacy form of its version (2026.11.21.1 was 2026.325.1), in the same branch
    /// folder as <see cref="GetProfilePath"/>.
    /// <para>
    /// A reader of an index that has been written before the <see cref="TimeVersion"/> (its versions are
    /// converted, see <see cref="SVersionTimeVersionExtensions.AsTimeVersion"/>) can find such a profile here.
    /// </para>
    /// </summary>
    /// <param name="version">The version.</param>
    /// <param name="prefix">Optional prefix. Typically ends with <paramref name="directorySeparator"/>.</param>
    /// <param name="suffix">Optional suffix. Typically an extension (".json").</param>
    /// <param name="directorySeparator">Directory separator to use.</param>
    /// <returns>The associated legacy path.</returns>
    public static string GetLegacyProfilePath( TimeVersion version, ReadOnlySpan<char> prefix = default, ReadOnlySpan<char> suffix = default, char directorySeparator = '/' )
    {
        ArgumentNullException.ThrowIfNull( version );
        var legacy = SVersion.Create( version.Year, version.Date.DayOfYear, version.ClashNumber, version.ToSVersion().Prerelease );
        var branchName = version.BranchName;
        return branchName.Length == 0
                ? $"{prefix}v{legacy}{suffix}"
                : $"{prefix}{branchName.Replace( '/', directorySeparator )}{directorySeparator}v{legacy}{suffix}";
    }

}
