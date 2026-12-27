using Sheas_Cealer_Droid.Consts;
using Sheas_Cealer_Droid.Utils;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace Sheas_Cealer_Droid.CealVpn;

internal sealed class CealVpnRule
{
    internal CealVpnRule(string fileKey, string[] domainPatterns, string sni, string ip)
    {
        FileKey = fileKey;
        DomainPatterns = domainPatterns;
        Sni = sni;
        Ip = ip;
    }

    internal string FileKey { get; }
    internal string[] DomainPatterns { get; }
    internal string Sni { get; }
    internal string Ip { get; }
}

internal sealed class CealVpnRuleMatcher
{
    private sealed class RulePattern
    {
        internal RulePattern(CealVpnRule rule, Regex includeRegex, Regex? excludeRegex, int score)
        {
            Rule = rule;
            IncludeRegex = includeRegex;
            ExcludeRegex = excludeRegex;
            Score = score;
        }

        internal CealVpnRule Rule { get; }
        internal Regex IncludeRegex { get; }
        internal Regex? ExcludeRegex { get; }
        internal int Score { get; }
    }

    private readonly List<RulePattern> rulePatterns = [];

    internal CealVpnRuleMatcher(IEnumerable<CealVpnRule> rules)
    {
        foreach (CealVpnRule rule in rules)
            foreach (string rawPattern in rule.DomainPatterns)
            {
                string pattern = rawPattern.Trim();

                if (pattern.Length == 0)
                    continue;

                if (pattern.StartsWith('$') || pattern.StartsWith('^'))
                    continue;

                string[] patternPair = pattern.Split('^', 2, StringSplitOptions.TrimEntries);
                string includePattern = patternPair[0].TrimStart('#');

                if (includePattern.Length == 0)
                    continue;

                string? excludePattern = patternPair.Length > 1 && patternPair[1].Length > 0 ? patternPair[1].TrimStart('#') : null;

                int literalCount = includePattern.Count(character => character != '*');
                int score = (includePattern.Contains('*') ? literalCount * 10 : 100000) + includePattern.Length;

                rulePatterns.Add(new(rule, BuildRegex(includePattern), excludePattern == null ? null : BuildRegex(excludePattern), score));
            }
    }

    internal static CealVpnRuleMatcher Load() => new(CealHostRuleService.BuildVpnRules(CealHostRuleService.LoadAllRuleFiles(MainConst.AppDataPath)));

    internal CealVpnRule? Match(string host)
    {
        string normalizedHost = NormalizeHost(host);

        if (normalizedHost.Length == 0 || IPAddress.TryParse(normalizedHost, out _))
            return null;

        RulePattern? bestPattern = null;

        foreach (RulePattern rulePattern in rulePatterns)
        {
            if (!rulePattern.IncludeRegex.IsMatch(normalizedHost))
                continue;

            if (rulePattern.ExcludeRegex != null && rulePattern.ExcludeRegex.IsMatch(normalizedHost))
                continue;

            if (bestPattern == null || rulePattern.Score > bestPattern.Score)
                bestPattern = rulePattern;
        }

        return bestPattern?.Rule;
    }

    internal static string NormalizeHost(string host) => host.Trim().TrimEnd('.').ToLowerInvariant();

    private static Regex BuildRegex(string wildcardPattern)
    {
        string regexPattern = Regex.Escape(wildcardPattern.ToLowerInvariant()).Replace("\\*", ".*");

        return new Regex($"^{regexPattern}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    }
}
