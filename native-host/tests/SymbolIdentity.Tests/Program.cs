// Copyright (C) 2026 lethargicpillow and AltiumRLoader contributors.
// GPL-3.0-only; see LICENSE.
using System;
using AltiumRLoaderHost;

// Exercise the production matcher, including the reported failures and
// alternating calls. This does not substitute for a live SDK import test.
var cases = new (string Mpn, string Symbol, bool Expected)[] {
    ("TPS92692PWPR", "TPS92692PWPR", true),
    ("MCP4728-E/UN", "MCP4728-E_UN", true),
    ("LM3429MH/NOPB", "LM3429MH_NOPB", true),
    ("LM3429MHX/NOPB", "LM3429MHX_NOPB", true),
    ("TPS92692PWPR", "TPS92692PWPR", true),
    ("LM3429MH/NOPB", "LM3429MHX_NOPB", false),
    ("TPS92692PWPR", "MCP4728-E_UN", false),
    ("LM3429MH/NOPB", "lm3429mh_nopb", true),
    ("MCP4728-E/UN", "MCP4728-E/UN", true),
    ("ABC(D)", "ABC_D_", true),
    ("ABC(D)/EF", "ABC_D__EF", true),
    ("ABC-D", "ABC_D", false),
    ("ABC/DEF", "ABCDEF", false),
    ("ABC/DEF", "ABC-DEF", false),
    ("ABC", "ABCD", false),
    ("ABC", " ABC", false),
    ("", "ABC", false),
    ("ABC", "", false),
    ("ABC", " ", false),
    (null, "ABC", false),
    ("ABC", null, false),
};
int failures = 0;
foreach (var (mpn, symbol, expected) in cases)
{
    bool actual = CbSdkImport.MatchesSamacSymbol(symbol, mpn);
    if (actual != expected)
    {
        Console.Error.WriteLine($"FAIL: MPN={mpn ?? "<null>"}; symbol={symbol ?? "<null>"}; expected={expected}; actual={actual}");
        failures++;
    }
}
Console.WriteLine($"SamacSys symbol identity: {cases.Length-failures}/{cases.Length} passed.");
return failures == 0 ? 0 : 1;
