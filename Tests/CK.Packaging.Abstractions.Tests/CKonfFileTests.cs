using NUnit.Framework;
using Shouldly;
using System;
using System.IO;
using System.Text;

namespace CK.Packaging.Abstractions.Tests;

[TestFixture]
public class CKonfFileTests
{
    static string NewTempFolder()
    {
        var p = Path.Combine( Path.GetTempPath(), "CKonfFileTests", Guid.NewGuid().ToString( "N" ) );
        Directory.CreateDirectory( p );
        return p;
    }

    [TestCase( "", null )]
    [TestCase( "ckonf.jsonc", "ckonf.jsonc" )]
    [TestCase( "ckonf.json", "ckonf.json" )]
    [TestCase( "ckonf.json,other.json", "ckonf.json" )]
    public void TryResolve_prefers_the_jsonc_and_falls_back_to_the_json( string names, string? expected )
    {
        var set = names.Split( ',', StringSplitOptions.RemoveEmptyEntries );
        CKonfFile.TryResolve( n => Array.IndexOf( set, n ) >= 0, out var fileName, out var error ).ShouldBeTrue();
        fileName.ShouldBe( expected );
        error.ShouldBeNull();
    }

    [Test]
    public void TryResolve_refuses_both_files()
    {
        CKonfFile.TryResolve( _ => true, out var fileName, out var error ).ShouldBeFalse();
        fileName.ShouldBeNull();
        error.ShouldBe( "Both 'ckonf.jsonc' and 'ckonf.json' exist: which one is right is unknown. 'ckonf.json' is the former name of 'ckonf.jsonc': one of them must be removed." );
    }

    [Test]
    public void TryFind_and_Write_move_the_file()
    {
        var folder = NewTempFolder();
        try
        {
            var jsonc = Path.Combine( folder, "ckonf.jsonc" );
            var json = Path.Combine( folder, "ckonf.json" );

            CKonfFile.TryFind( folder, out var path, out var error ).ShouldBeTrue();
            path.ShouldBeNull();

            File.WriteAllText( json, "{}" );
            CKonfFile.TryFind( folder, out path, out error ).ShouldBeTrue();
            path.ShouldBe( json );

            File.WriteAllText( jsonc, "{}" );
            CKonfFile.TryFind( folder, out path, out error ).ShouldBeFalse();
            path.ShouldBeNull();
            error.ShouldStartWith( $"Both '{jsonc}' and '{json}' exist" );

            File.Delete( jsonc );
            CKonfFile.Write( folder, "{ /*c*/ }"u8 ).ShouldBe( jsonc );
            File.Exists( json ).ShouldBeFalse( "The writer moves the file." );
            File.ReadAllText( jsonc, Encoding.UTF8 ).ShouldBe( "{ /*c*/ }" );
            CKonfFile.TryFind( folder, out path, out error ).ShouldBeTrue();
            path.ShouldBe( jsonc );

            CKonfFile.Write( folder, "{}"u8 ).ShouldBe( jsonc, "No fallback: the file is overwritten." );
            File.ReadAllText( jsonc, Encoding.UTF8 ).ShouldBe( "{}" );
        }
        finally
        {
            Directory.Delete( folder, true );
        }
    }
}
