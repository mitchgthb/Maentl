using System.IO.Compression;
using System.Text;
using BL;
using BL.Clients;
using BL.Import;
using Maentl.Tests.Integration;

namespace Maentl.Tests;

/// <summary>Parsing and normalisation for the client import (no database needed).</summary>
public class ImportParsingTests
{
    [Theory]
    [InlineData("jansen.nl", "jansen.nl")]
    [InlineData("https://www.Jansen.NL/contact?x=1", "jansen.nl")]
    [InlineData("@jansen.nl", "jansen.nl")]
    [InlineData("piet@sub.jansen.nl", "sub.jansen.nl")]
    [InlineData("not a domain", null)]
    [InlineData("localhost", null)]
    [InlineData("jan<script>.nl", null)]
    public void Domains_are_normalised_or_rejected(string input, string? expected) =>
        Assert.Equal(expected, ClientRules.NormalizeDomain(input));

    [Fact]
    public void Free_mail_domains_are_never_kept()
    {
        var (domains, problems) = ClientRules.CleanDomains(["gmail.com", "jansen.nl", "hotmail.nl"]);
        Assert.Equal(["jansen.nl"], domains);
        Assert.Equal(2, problems.Count);
    }

    [Theory]
    [InlineData("12345678", "12345678")]
    [InlineData("1234567", "01234567")] // Excel dropped the leading zero
    [InlineData("1234 5678", "12345678")]
    [InlineData("123", null)]
    public void Kvk_numbers(string input, string? expected) => Assert.Equal(expected, ClientRules.NormalizeKvk(input));

    [Theory]
    [InlineData("NL123456789B01", "NL123456789B01")]
    [InlineData("nl 1234.56.789.b01", "NL123456789B01")]
    [InlineData("DE123456789", null)]
    public void Vat_numbers(string input, string? expected) => Assert.Equal(expected, ClientRules.NormalizeVat(input));

    [Theory]
    [InlineData("111222333", true)]   // passes the elfproef
    [InlineData("123456782", true)]
    [InlineData("123456789", false)]
    [InlineData("12345678", false)]
    [InlineData("NL111222333", false)]
    public void Bsn_detection(string input, bool expected) => Assert.Equal(expected, ClientRules.LooksLikeBsn(input));

    [Fact]
    public void Csv_with_semicolons_quotes_and_bom()
    {
        var csv = "﻿klantnummer;naam\r\n1001;\"Jansen; Zn \"\"BV\"\"\"\r\n\r\n1002;Smit\r\n";
        var table = TableReader.ReadCsv(new MemoryStream(Encoding.UTF8.GetBytes(csv)));
        Assert.Equal(["klantnummer", "naam"], table.Headers);
        Assert.Equal(2, table.Rows.Count);
        Assert.Equal("Jansen; Zn \"BV\"", table.Rows[0][1]);
    }

    [Fact]
    public void Csv_in_windows_1252_is_read()
    {
        var bytes = Encoding.Latin1.GetBytes("naam,plaats\nCafé Één,Zwolle\n");
        var table = TableReader.ReadCsv(new MemoryStream(bytes));
        Assert.Equal("Café Één", table.Rows[0][0]);
    }

    [Fact]
    public void Xlsx_first_sheet_is_read()
    {
        var xlsx = XlsxBuilder.Build([["klantnummer", "naam"], ["1001", "Jansen BV"]]);
        var table = TableReader.ReadXlsx(new MemoryStream(xlsx));
        Assert.Equal("Jansen BV", table.Rows[0][1]);
    }

    [Fact]
    public void Xlsx_with_a_dtd_is_refused()
    {
        // XXE / billion-laughs attempt: DTDs are prohibited outright.
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            XlsxBuilder.Write(zip, "xl/worksheets/sheet1.xml",
                """<?xml version="1.0"?><!DOCTYPE x [<!ENTITY e SYSTEM "file:///etc/passwd">]><worksheet><sheetData><row r="1"><c r="A1" t="inlineStr"><is><t>&e;</t></is></c></row></sheetData></worksheet>""");
        }
        buffer.Position = 0;
        Assert.ThrowsAny<System.Xml.XmlException>(() => TableReader.ReadXlsx(buffer));
    }

    [Fact]
    public void Unsupported_files_are_refused()
    {
        var error = Assert.Throws<DomainException>(() => TableReader.Read(new MemoryStream([1, 2, 3]), "clients.exe"));
        Assert.Equal(DomainErrorKind.Invalid, error.Kind);
        Assert.Throws<DomainException>(() => TableReader.Read(new MemoryStream([1, 2, 3]), "clients.xlsx"));
    }
}
