## Microsoft.Extensions.Logging.Abstractions Verification

This document provides the verification evidence for the `Microsoft.Extensions.Logging.Abstractions`
OTS software item.

### Required Functionality

Microsoft.Extensions.Logging.Abstractions provides the `ILogger`, `ILogger<T>` and `ILoggerFactory`
contract through which the application's units write log entries, with message templates,
structured properties and scopes, to the configured provider.

### Verification Approach

The library has no self-validation. It is verified by the application's tests that log through the
contract: one writes an entry through the logger the Logging subsystem configures and finds it in the
log file; the others forward structured properties and scopes through a wrapped `ILogger`.

### Test Scenarios

#### LoggingSetup_Initialize_LogEntryWritten_AppearsInLogFileUnderLogsSubfolder

**Scenario**: A log entry is written through an `ILogger` created from the configured
`ILoggerFactory`.

**Expected**: The entry appears in the rolling log file under the `logs` subfolder.

**Requirement coverage**: `AgentControl-OTS-LoggingAbstractions-Logger`.

#### SecretRedactingLogger_Log_StructuredPropertyValues_AreRedactedAndStructureIsKept

**Scenario**: A message template with structured properties is logged through a wrapped `ILogger`.

**Expected**: The wrapped logger receives the structured properties with their names kept.

**Requirement coverage**: `AgentControl-OTS-LoggingAbstractions-Logger`.

#### SecretRedactingLogger_BeginScope_TextAndStructuredState_AreRedacted

**Scenario**: Text and structured logging scopes are begun through a wrapped `ILogger`.

**Expected**: The wrapped logger receives both scopes.

**Requirement coverage**: `AgentControl-OTS-LoggingAbstractions-Logger`.
