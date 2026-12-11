using CK.Core;
using NUnit.Framework;
using Shouldly;
using System;
using System.IO;

namespace CK.Packaging.Abstractions.Tests;

[TestFixture]
public class StackLayoutTests
{
    static string NewTempFolder()
    {
        var p = Path.Combine( Path.GetTempPath(), "StackLayoutTests", Guid.NewGuid().ToString( "N" ) );
        Directory.CreateDirectory( p );
        return p;
    }

    [Test]
    public void the_paths_of_a_World()
    {
        var stack = Path.Combine( Path.GetTempPath(), "S", ".PublicStack" );
        StackLayout.GetStackRoot( stack ).ShouldBe( Path.Combine( Path.GetTempPath(), "S" ) );
        StackLayout.GetPublishedFolder( stack, null ).ShouldBe( Path.Combine( stack, "Published" ) );
        StackLayout.GetPublishedFolder( stack, "@net8" ).ShouldBe( Path.Combine( stack, "@net8", "Published" ) );
        StackLayout.GetLocalNuGetFeed( stack, null ).ShouldBe( Path.Combine( stack, "$Local", "NuGet" ) );
        StackLayout.GetLocalNuGetFeed( stack, "@net8" ).ShouldBe( Path.Combine( stack, "$Local", "@net8", "NuGet" ) );
        StackLayout.GetLocalProfilePath( stack, "@net8" ).ShouldBe( Path.Combine( stack, "$Local", "@net8", "LocalProfile.json" ) );
        StackLayout.GetDefinitionFilePath( stack, WorldName.Parse( "CK" ) ).ShouldBe( Path.Combine( stack, "CK.xml" ) );
        StackLayout.GetDefinitionFilePath( stack, WorldName.Parse( "CK@net8" ) ).ShouldBe( Path.Combine( stack, "@net8", "CK@net8.xml" ) );

        Should.Throw<ArgumentException>( () => StackLayout.GetPublishedFolder( Path.Combine( Path.GetTempPath(), "S" ), null ) );
        Should.Throw<ArgumentException>( () => StackLayout.GetPublishedFolder( stack, "net8" ) );
    }

    [Test]
    public void FindStackRepositoryFolder_walks_up_and_finds_the_public_one_first()
    {
        var root = NewTempFolder();
        try
        {
            var deep = Path.Combine( root, "Core", "X-Core", "Src" );
            Directory.CreateDirectory( deep );
            StackLayout.FindStackRepositoryFolder( deep ).ShouldBeNull();

            Directory.CreateDirectory( Path.Combine( root, ".PrivateStack" ) );
            StackLayout.FindStackRepositoryFolder( deep ).ShouldBe( Path.Combine( root, ".PrivateStack" ) );
            Directory.CreateDirectory( Path.Combine( root, ".PublicStack", "Published" ) );
            StackLayout.FindStackRepositoryFolder( deep ).ShouldBe( Path.Combine( root, ".PublicStack" ) );
            // From inside the Stack repository folder.
            StackLayout.FindStackRepositoryFolder( Path.Combine( root, ".PrivateStack" ) ).ShouldBe( Path.Combine( root, ".PrivateStack" ) );
            StackLayout.FindStackRepositoryFolder( Path.Combine( root, ".PublicStack", "Published" ) ).ShouldBe( Path.Combine( root, ".PublicStack" ) );
        }
        finally
        {
            Directory.Delete( root, true );
        }
    }

    [Test]
    public void TryReadStackUrl_reads_the_origin_remote()
    {
        var root = NewTempFolder();
        try
        {
            var stack = Path.Combine( root, ".PublicStack" );
            StackLayout.TryReadStackUrl( stack, out _ ).ShouldBeFalse();
            Directory.CreateDirectory( Path.Combine( stack, ".git" ) );
            File.WriteAllText( Path.Combine( stack, ".git", "config" ), """
                [core]
                	bare = false
                [remote "upstream"]
                	url = https://github.com/other/Other-Stack
                [remote "origin"]
                	url = https://github.com/signature-opensource/CK-Stack
                	fetch = +refs/heads/*:refs/remotes/origin/*
                """ );
            StackLayout.TryReadStackUrl( stack, out var url ).ShouldBeTrue();
            url.ShouldBe( new Uri( "https://github.com/signature-opensource/CK-Stack" ) );
        }
        finally
        {
            Directory.Delete( root, true );
        }
    }
}
