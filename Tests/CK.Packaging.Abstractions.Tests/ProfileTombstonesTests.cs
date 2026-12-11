using CK.Core;
using NUnit.Framework;
using Shouldly;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace CK.Packaging.Abstractions.Tests;

/// <summary>
/// The tombstones (the produced packages of retired projects) and the retired packages of a profile, and the shared
/// "does a profile carry the versions of a solution" logic.
/// </summary>
[TestFixture]
public class ProfileTombstonesTests
{
    static PublishedProfile Create( string[] tombstones, string[] retired, params string[] produced )
    {
        return new PublishedProfile( TestModel.StackUrl,
                                     TestModel.World,
                                     TestModel.TV( TestModel.ProfileVersion ),
                                     [TestModel.Repo( "One", 1, produced )],
                                     tombstones: [.. tombstones],
                                     retired: TestModel.Packages( retired ) );
    }

    [Test]
    public void a_profile_has_no_tombstone_nor_retired_package_by_default()
    {
        var p = TestModel.SampleProfile();
        p.Tombstones.ShouldBeEmpty();
        p.Retired.ShouldBeEmpty();
        p.IsTombstone( "CK.One" ).ShouldBeFalse();
        p.TryGetRetired( "CK.One", out _ ).ShouldBeFalse();
        p.ToJsonString( indented: false ).ShouldNotContain( "Tombstones" );
        p.ToJsonString( indented: false ).ShouldNotContain( "Retired" );
    }

    [Test]
    public void tombstones_are_retired_and_sorted()
    {
        var p = Create( ["CK.Zed", "ck.alpha"],
                        ["CK.Zed@18.0.0", "CK.Alpha@4.0.0", "CK.Gone@2.0.0"],
                        "CK.Alpha@4.0.0", "CK.Zed@18.0.0", "CK.Alive@1.0.0" );
        p.Tombstones.ShouldBe( ["ck.alpha", "CK.Zed"] );
        p.Retired.Select( r => r.ToString() ).ShouldBe( ["CK.Alpha@4.0.0", "CK.Gone@2.0.0", "CK.Zed@18.0.0"] );
        p.IsTombstone( "CK.ALPHA" ).ShouldBeTrue();
        p.IsTombstone( "CK.Alive" ).ShouldBeFalse();
        // A retired package that is not produced any more is not a tombstone of this profile.
        p.IsTombstone( "CK.Gone" ).ShouldBeFalse();
        p.TryGetRetired( "ck.gone", out var gone ).ShouldBeTrue();
        gone.ShouldBe( TestModel.Package( "CK.Gone@2.0.0" ) );
        p.TryGetRetired( "CK.Alive", out _ ).ShouldBeFalse();
    }

    [Test]
    public void tombstones_and_retired_packages_are_checked()
    {
        Should.Throw<ArgumentException>( () => Create( ["CK.Unknown"], ["CK.Unknown@1.0.0"], "CK.One@1.0.0" ) )
              .Message.ShouldStartWith( "Tombstone 'CK.Unknown' is not a produced package of the profile." );
        Should.Throw<ArgumentException>( () => Create( ["CK.One", "ck.one"], ["CK.One@1.0.0"], "CK.One@1.0.0" ) )
              .Message.ShouldContain( "appears more than once in the profile." );
        Should.Throw<ArgumentException>( () => Create( ["CK.One"], [], "CK.One@1.0.0" ) )
              .Message.ShouldStartWith( "Tombstone 'CK.One@1.0.0' must also be a retired package." );
        Should.Throw<ArgumentException>( () => Create( ["CK.One"], ["CK.One@0.9.0"], "CK.One@1.0.0" ) )
              .Message.ShouldStartWith( "Retired package 'CK.One@0.9.0' is the tombstone 'CK.One@1.0.0' of this profile: its version must be the produced one." );
        // A package produced again (a "reborn" one) is no more retired.
        Should.Throw<ArgumentException>( () => Create( [], ["CK.One@1.0.0"], "CK.One@2.0.0" ) )
              .Message.ShouldStartWith( "Retired package 'CK.One@1.0.0' is produced by this profile ('CK.One@2.0.0') and is not a tombstone" );
        Should.Throw<ArgumentException>( () => Create( [], ["CK.Gone@1.0.0", "ck.gone@2.0.0"], "CK.One@1.0.0" ) )
              .Message.ShouldStartWith( "Retired package 'ck.gone' appears more than once in the profile" );
    }

    [Test]
    public void tombstones_and_retired_packages_round_trip_and_survive_Deprecate()
    {
        var p = Create( ["CK.Zed"], ["CK.Zed@18.0.0", "CK.Gone@2.0.0"], "CK.Zed@18.0.0", "CK.Alive@1.0.0" ).Deprecate();
        var json = p.ToJsonString( indented: false );
        json.ShouldEndWith( """
            "Upstreams":[],"Tombstones":["CK.Zed"],"Retired":["CK.Gone@2.0.0","CK.Zed@18.0.0"]}
            """ );
        var back = PublishedProfile.Parse( p.ToUtf8Bytes() );
        back.ToJsonString().ShouldBe( p.ToJsonString() );
        back.IsDeprecated.ShouldBeTrue();
        back.Tombstones.ShouldBe( ["CK.Zed"] );
        back.Retired.ShouldBe( p.Retired );
    }

    [Test]
    public void Carries_ignores_the_packages_that_are_not_of_the_World()
    {
        var p = Create( [], [], "CK.One@1.0.0", "CK.Two@2.0.0" );
        var world = new HashSet<string>( ["CK.One", "CK.Two", "CK.Three"], StringComparer.OrdinalIgnoreCase );

        p.Carries( TestModel.Packages( "ck.one@1.0.0", "NUnit@4.2.2" ), world ).ShouldBeTrue();
        p.Carries( TestModel.Packages( "CK.One@1.0.0", "CK.Two@2.0.1" ), world ).ShouldBeFalse();
        // A package of the World that this profile doesn't produce.
        p.Carries( TestModel.Packages( "CK.Three@1.0.0" ), world ).ShouldBeFalse();
    }

    [Test]
    public void GetCandidates_lists_the_groups_named_by_the_versions_alive_first()
    {
        var index = new PublishedIndex( [TestModel.TV( "2026.11.21" ), TestModel.TV( "2026.11.23" ), TestModel.TV( "2026.11.22-0.uc" ), TestModel.TV( "2026.11.24-alpha" )],
                                        [TestModel.TV( "2026.11.25" )] );
        // A stable version and an explo/uc one; the third-party version names the stable group too, it changes nothing.
        index.GetCandidates( TestModel.Packages( "CK.One@1.0.0", "CK.Two@2.0.0-0.uc.3", "NUnit@4.2.2" ) )
             .Select( v => v.ToString() )
             .ShouldBe( ["2026.11.23", "2026.11.22-0.uc", "2026.11.21", "2026.11.25"] );
        index.GetCandidates( [] ).ShouldBeEmpty();
    }
}
