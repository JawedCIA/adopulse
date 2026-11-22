namespace AdoPulse.AzureDevOps;

/// <summary>Read Identities' searchFilter values (api-version 7.0, F-052).</summary>
public enum IdentitySearch
{
    AccountName,
    DisplayName,
    MailAddress,

    /// <summary>Display name, account name, or unique name.</summary>
    General,

    /// <summary>Only Azure DevOps groups.</summary>
    LocalGroupName,
}

/// <summary>Read Identities' queryMembership values (api-version 7.0, F-052).</summary>
public enum IdentityMembership
{
    None,
    Direct,
    Expanded,
    ExpandedUp,
    ExpandedDown,
}
