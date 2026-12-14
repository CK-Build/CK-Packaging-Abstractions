using NUnit.Framework;
using Shouldly;
using System;
using System.Text;

namespace CK.Packaging.Abstractions.Tests;

[TestFixture]
public class ConfiguratorKeyTests
{
    static byte[] U( string s ) => Encoding.UTF8.GetBytes( s );

    [Test]
    public void Read_skips_the_comments_and_the_other_keys()
    {
        var content = U( """
            {
              // The catalog.
              "Domain": { "$configurator": { "World": "nope" } },
              "$Configurator": { /* c */ "version": "2026.1.1", "world": "https://github.com/CK-Build/CK-Stack", },
            }
            """ );
        var key = ConfiguratorKey.Read( content ).ShouldNotBeNull();
        key.World.ShouldBe( "https://github.com/CK-Build/CK-Stack" );
        key.Version.ShouldBe( "2026.1.1" );
    }

    [TestCase( """{ "$configurator": { "Version": "2026.1.1" } }""" )]
    [TestCase( """{ "$configurator": { "World": " " } }""" )]
    [TestCase( """{ "$configurator": "https://github.com/CK-Build/CK-Stack" }""" )]
    [TestCase( """{ "Other": 1 }""" )]
    [TestCase( """[ 1 ]""" )]
    [TestCase( """{ "$configurator": { "World": """ )]
    public void Read_returns_null_without_a_World( string content )
    {
        ConfiguratorKey.Read( U( content ) ).ShouldBeNull();
    }

    [Test]
    public void SetVersion_only_changes_the_Version_string()
    {
        var withVersion = U( "\uFEFF{ \"$configurator\": { \"World\": \"W\", /*v*/ \"Version\": \"2020.1.1\" } }" );
        var key = ConfiguratorKey.Read( withVersion ).ShouldNotBeNull();
        Encoding.UTF8.GetString( key.SetVersion( withVersion, "2026.12.14" ) )
                .ShouldBe( "\uFEFF{ \"$configurator\": { \"World\": \"W\", /*v*/ \"Version\": \"2026.12.14\" } }" );

        var noVersion = U( "{ \"$configurator\": { \"World\": \"W\" /*w*/ } }" );
        key = ConfiguratorKey.Read( noVersion ).ShouldNotBeNull();
        key.Version.ShouldBeNull();
        Encoding.UTF8.GetString( key.SetVersion( noVersion, "2026.12.14" ) )
                .ShouldBe( "{ \"$configurator\": { \"World\": \"W\", \"Version\": \"2026.12.14\" /*w*/ } }" );
    }

    [TestCase( "https://github.com/CK-Build/CK-Stack", "https://github.com/ck-build/ck-stack.git", null, true )]
    [TestCase( "https://github.com/CK-Build/CK-Stack/", "https://github.com/CK-Build/CK-Stack", null, true )]
    [TestCase( "https://github.com/CK-Build/CK-Stack/tree/main/@net8", "https://github.com/CK-Build/CK-Stack", "@net8", true )]
    [TestCase( "https://github.com/CK-Build/CK-Stack/tree/main/@net8", "https://github.com/CK-Build/CK-Stack", null, false )]
    [TestCase( "https://github.com/CK-Build/CK-Stack", "https://github.com/CK-Build/CK-Stack", "@net8", false )]
    [TestCase( "https://github.com/CK-Build/Other-Stack", "https://github.com/CK-Build/CK-Stack", null, false )]
    [TestCase( "C:\\Dev\\CK", "https://github.com/CK-Build/CK-Stack", null, false )]
    public void Designates_a_World( string world, string stackUrl, string? ltsName, bool expected )
    {
        var key = ConfiguratorKey.Read( U( $$"""{ "$configurator": { "World": {{System.Text.Json.JsonSerializer.Serialize( world )}} } }""" ) ).ShouldNotBeNull();
        key.Designates( new Uri( stackUrl ), ltsName ).ShouldBe( expected );
    }
}
