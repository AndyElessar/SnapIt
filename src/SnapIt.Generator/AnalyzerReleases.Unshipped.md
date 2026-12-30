; Unshipped analyzer release
; https://github.com/dotnet/roslyn/blob/main/src/RoslynAnalyzers/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
SNAP001 | SnapIt | Error | Snap is called outside a test method
SNAP002 | SnapIt | Warning | Snapshot value does not override ToString
SNAP003 | SnapIt | Error | Several Snap calls share one snapshot file
SNAP004 | SnapIt | Error | Test framework version is not supported
SNAP005 | SnapIt | Error | SnapIt.Internal is only for generated code
SNAP006 | SnapIt | Error | Snap call cannot be intercepted
SNAP007 | SnapIt | Error | Two Snap calls use the same snapshot file
SNAP008 | SnapIt | Warning | Test parameter type does not override ToString
SNAP009 | SnapIt | Error | Snap result is not used
SNAP010 | SnapIt | Warning | String collection is joined without separators
SNAP011 | SnapIt | Warning | Case name of a parameterized test is a constant
SNAP012 | SnapIt | Error | Async code is used as a synchronous writer
SNAP013 | SnapIt | Error | Target framework is not known
SNAP014 | SnapIt | Warning | Interpolated string contains an exception
