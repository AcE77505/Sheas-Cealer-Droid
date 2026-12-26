using Sheas_Cealer_Droid.CealVpn;
using Sheas_Cealer_Droid.Consts;
using Sheas_Cealer_Droid.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Sheas_Cealer_Droid.Utils;

internal static class CealHostRuleService
{
    internal static string GetRuleFileNameKey(string fileName) =>
        MainConst.CealHostPrefixRegex().Replace(Path.GetFileNameWithoutExtension(fileName), string.Empty);

    internal static List<CealHostRule?>? ParseRuleFile(string fullPath)
    {
        if (!File.Exists(fullPath))
            return null;

        try
        {
            string cealHost = File.ReadAllText(fullPath);

            if (cealHost.Length == 0)
                return [];

            JsonDocumentOptions cealHostOptions = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };
            JsonElement cealHostArray = JsonDocument.Parse(cealHost, cealHostOptions).RootElement;

            List<CealHostRule?> cealHostRulesList = [];

            foreach (JsonElement cealHostRule in cealHostArray.EnumerateArray())
            {
                if (!CealHostRuleValidator.IsValid(cealHostRule))
                {
                    cealHostRulesList.Add(null);

                    continue;
                }

                string cealHostDomains = cealHostRule[0].ToString();
                string? cealHostSni = cealHostRule[1].GetString()?.Trim();
                string cealHostIp = string.IsNullOrWhiteSpace(cealHostRule[2].GetString()) ? "127.0.0.1" : cealHostRule[2].GetString()!.Trim();

                cealHostRulesList.Add(new(cealHostDomains, cealHostSni, cealHostIp));
            }

            return cealHostRulesList;
        }
        catch
        {
            return null;
        }
    }

    internal static SortedDictionary<string, List<CealHostRule?>?> LoadAllRuleFiles(string directory)
    {
        SortedDictionary<string, List<CealHostRule?>?> cealHostRulesDict = [];
        string[] cealHostFiles;

        try { cealHostFiles = Directory.GetFiles(directory, "Cealing-Host-*.json"); }
        catch { return cealHostRulesDict; }

        foreach (string cealHostFile in cealHostFiles)
            cealHostRulesDict[GetRuleFileNameKey(cealHostFile)] = ParseRuleFile(cealHostFile);

        return cealHostRulesDict;
    }

    internal static string BuildCealArgs(SortedDictionary<string, List<CealHostRule?>?> cealHostRulesDict, out List<CealHostRule?> cealHostRulesList)
    {
        cealHostRulesList = [];
        string hostRules = string.Empty;
        string hostResolverRules = string.Empty;
        int emptySniIndex = 0;

        foreach (KeyValuePair<string, List<CealHostRule?>?> cealHostRulesPair in cealHostRulesDict)
            foreach (CealHostRule? cealHostRule in cealHostRulesPair.Value ?? [])
            {
                if (cealHostRule == null)
                {
                    cealHostRulesList.Add(null);

                    continue;
                }

                string[] cealHostDomainArray = JsonSerializer.Deserialize<string[]>(cealHostRule.Domains)!;
                string cealHostDomains = string.Empty;
                string cealHostSniWithoutEmpty = string.IsNullOrEmpty(cealHostRule.Sni) ? $"{cealHostRulesPair.Key}{emptySniIndex++}" : cealHostRule.Sni;
                bool isCealHostDomainArrayContainsValidDomain = false;

                foreach (string cealHostDomain in cealHostDomainArray)
                {
                    cealHostDomains += cealHostDomain + ',';

                    if (cealHostDomain.StartsWith('$') || cealHostDomain.StartsWith('^'))
                        continue;

                    isCealHostDomainArrayContainsValidDomain = true;

                    string[] cealHostDomainPair = cealHostDomain.Split('^', 2, StringSplitOptions.TrimEntries);

                    hostRules += $"MAP {cealHostDomainPair[0].TrimStart('#')} {cealHostSniWithoutEmpty}," +
                        (!string.IsNullOrEmpty(cealHostDomainPair.ElementAtOrDefault(1)) ? $"EXCLUDE {cealHostDomainPair[1]}," : string.Empty);
                }

                cealHostRulesList.Add(new(cealHostRulesPair.Key, cealHostDomains.TrimEnd(','), string.IsNullOrEmpty(cealHostRule.Sni) ? "--" : cealHostRule.Sni, cealHostRule.Ip));

                if (isCealHostDomainArrayContainsValidDomain)
                    hostResolverRules += $"MAP {cealHostSniWithoutEmpty} {cealHostRule.Ip},";
            }

        return @$"--host-rules=""{hostRules.TrimEnd(',')}"" --host-resolver-rules=""{hostResolverRules.TrimEnd(',')}"" --test-type --ignore-certificate-errors";
    }

    internal static List<CealVpnRule> BuildVpnRules(SortedDictionary<string, List<CealHostRule?>?> cealHostRulesDict)
    {
        List<CealVpnRule> cealVpnRulesList = [];
        int emptySniIndex = 0;

        foreach (KeyValuePair<string, List<CealHostRule?>?> cealHostRulesPair in cealHostRulesDict)
            foreach (CealHostRule? cealHostRule in cealHostRulesPair.Value ?? [])
            {
                if (cealHostRule == null)
                    continue;

                string[] cealHostDomainArray = JsonSerializer.Deserialize<string[]>(cealHostRule.Domains) ?? [];
                string cealHostSniWithoutEmpty = string.IsNullOrEmpty(cealHostRule.Sni) ? $"{cealHostRulesPair.Key}{emptySniIndex++}" : cealHostRule.Sni;

                cealVpnRulesList.Add(new(cealHostRulesPair.Key, cealHostDomainArray, cealHostSniWithoutEmpty, cealHostRule.Ip));
            }

        return cealVpnRulesList;
    }
}
