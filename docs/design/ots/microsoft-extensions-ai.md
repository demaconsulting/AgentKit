## Microsoft.Extensions.AI

### Purpose

`Microsoft.Extensions.AI` is the chat-client middleware library of the .NET AI extensions: the
decorating clients and the pipeline builder layered over the `IChatClient` abstraction. AgentKit does
not implement a tool-calling loop or a pipeline builder of its own; it composes these. The package is
not referenced directly: AgentKitAgentsChatClient receives it transitively through
`Microsoft.Agents.AI`, so it ships with that package.

### Features Used

- `FunctionInvokingChatClient` — the function-invocation loop. `ChatClientProviderSessionFactory`
  installs one above the client an application supplies, because a session declares its tools on
  every request and a bare client would emit tool calls nothing answers
- `ChatClientBuilder` — the pipeline builder whose `Use` composes a decorating client outermost first;
  `ChatClientAgentFactory.UseImagePromotion` and `UseModelSettings` register AgentKit's decorators
  through it, and `UseImagePromotion` refuses a pipeline whose function-invocation loop sits beneath it

### Integration Pattern

`ChatClientProviderSessionFactory` constructs one `FunctionInvokingChatClient`, shared by every session it
creates, and places AgentKit's own request-fact recorder beneath it. The loop reuses the options it was
given for each request of a turn, copying them as it goes while keeping their additional properties, which
is how the per-turn capture a session passes in the options reaches the recorder on every request. Neither
wrapper is disposed by the
session: the client at the bottom of the chain is the application's and outlives every session a
rotation creates. `ChatClientAgentFactory` extends `ChatClientBuilder` with its decorator
registrations and inspects the built pipeline for a `FunctionInvokingChatClient` to keep the
image-promoting decorator beneath the loop. OllamaSharp also brings this package to
AgentKitAgentsOllama, but no unit of that package uses it.
