## Microsoft.Extensions.AI Verification

This document provides the verification evidence for the `Microsoft.Extensions.AI` OTS software item.

### Required Functionality

`Microsoft.Extensions.AI` supplies the chat-client middleware AgentKitAgentsChatClient composes:
`FunctionInvokingChatClient`, the loop that answers a model's tool calls, which the session factory
installs above the client an application supplies, and `ChatClientBuilder`, through which a host
composes a chat client pipeline and installs AgentKit's image-promoting decorator.

### Verification Approach

This OTS item is a runtime library with no self-validation CLI. Per `software-items.md`, it is verified
through AgentKit's own tests, which run a real `FunctionInvokingChatClient` over scripted providers and
build pipelines through a real `ChatClientBuilder`, observing that each behaves as the placement around
it assumes. These tests run on every platform with no platform filter.

### Test Scenarios

#### ChatClientProviderSessionFactory_CreateAsync_SeededTool_IsInvokedAndItsResultReachesTheTranscript

**Scenario**: A session is created with a tool seeded into it, and a provider is scripted to call
that tool and then answer.

**Expected**: The tool runs, its result goes back to the provider in a further request, and the call
and result are both recorded in the transcript the turn produces.

**Requirement coverage**: `AgentKit-OTS-MicrosoftExtensionsAI-FunctionInvokingChatClient`.

#### RequestFactRecordingChatClient_BeneathToolInvocation_CaptureSurvivesOptionCloning

**Scenario**: A tool-calling turn is run through a real `FunctionInvokingChatClient` over a provider
scripted to report a different prompt size for each of the two requests it takes, with a turn capture
in the options the loop is given.

**Expected**: Two requests are made, each reaches the recorder beneath the loop still carrying the
capture, and the response the loop returns reports the two input-token counts added together.

**Requirement coverage**: `AgentKit-OTS-MicrosoftExtensionsAI-FunctionInvokingChatClient`.

#### ChatClientAgentFactory_UseImagePromotion_InstallsDecoratorBeneathFunctionInvocation

**Scenario**: A pipeline is built with `UseFunctionInvocation().UseImagePromotion()` over a provider
scripted to call an image tool.

**Expected**: `ChatClientBuilder` composes the decorator beneath the loop, so the provider's second
request carries the promoted image.

**Requirement coverage**: `AgentKit-OTS-MicrosoftExtensionsAI-ChatClientBuilder`.

#### ChatClientAgentFactory_UseImagePromotion_AboveFunctionInvocation_Throws

**Scenario**: A pipeline is built with `UseImagePromotion().UseFunctionInvocation()`.

**Expected**: `ChatClientBuilder` hands the registered factory the client beneath it, which already
contains the loop, so building throws.

**Requirement coverage**: `AgentKit-OTS-MicrosoftExtensionsAI-ChatClientBuilder`.

### Requirements Coverage

- **`AgentKit-OTS-MicrosoftExtensionsAI-FunctionInvokingChatClient`**:
  ChatClientProviderSessionFactory_CreateAsync_SeededTool_IsInvokedAndItsResultReachesTheTranscript,
  RequestFactRecordingChatClient_BeneathToolInvocation_CaptureSurvivesOptionCloning
- **`AgentKit-OTS-MicrosoftExtensionsAI-ChatClientBuilder`**:
  ChatClientAgentFactory_UseImagePromotion_InstallsDecoratorBeneathFunctionInvocation,
  ChatClientAgentFactory_UseImagePromotion_AboveFunctionInvocation_Throws
