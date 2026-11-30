using Anthropic.Models.Messages;
using Microsoft.Extensions.DependencyInjection;
using UnrealAgent.Backend.Agent;
using UnrealAgent.Backend.Auth;
using UnrealAgent.Backend.Conversation;
using UnrealAgent.Backend.Core;
using UnrealAgent.Backend.Prompt;
using UnrealAgent.Backend.Tool;
using UnrealAgent.Backend.Tool.Tools;
using Block = UnrealAgent.Backend.Core.Block;

var Services = new ServiceCollection(); // 반드시 필요

// ── Auth 모듈 ──
Services.AddSingleton<AuthConfig>(); // AuthConfig 유일성을 보장 (AddSingleton 싱글톤으로 등록해서)
Services.AddHttpClient("OAuth", C => C.Timeout = TimeSpan.FromSeconds(30));

// ── Agent 모듈 (에이전트 루프 + 세션) ──
Services.AddSingleton<AgentSession>();

// ── Runtime 모듈 ──
Services.AddSingleton<PromptBuilder>();

// ── Tool 모듈 ──
Services.AddSingleton<ToolRegistry>();
Services.AddSingleton<ToolExecutor>();

// 싱글톤으로 생성해두면, 생성자에서 쉽게 사용 가능 // AuthConfig a = new(new test()) 해줄필요없음
// 등록하면 항상 빌드를 해야함

// 여기서 빌드 과정에서 생성자에서 뭐가 필요한지 실행시켜주는 곳임
var Provider = Services.BuildServiceProvider();

var Auth = Provider.GetRequiredService<AuthConfig>();
var AgentSession = Provider.GetRequiredService<AgentSession>();
var PromptBuilder = Provider.GetRequiredService<PromptBuilder>();
Provider.GetRequiredService<ToolRegistry>().DiscoverTools(typeof(WebSearch).Assembly);
var ToolExecutor = Provider.GetRequiredService<ToolExecutor>();
// ToolRegistry를 가져와서 DiscoverTools를 한번 순회를 해줘야 등록이 된다.
// WebSearch, 백엔드 안에 있는 모든 프로젝트 안에있는 것들을 가져오는게 Assembly임
// 백엔드의 모든 클래스를 다 순회하면서 등록하게 됌
// 시작할 때 딱 한번만 함

Auth.Load();

// 존재 확인
if (!Auth.IsApiKeyConfigured())
{
    Console.Write("API Key 입력 : ");
    string? Key = Console.ReadLine();

    if (string.IsNullOrWhiteSpace(Key))
    {
        Console.WriteLine("API Key가 입력되지 않았습니다.");
        return;
    }
    
    Auth.SetApiKey(Key);
    Console.WriteLine("API key 저장 완료");
}

while (true)
{
    Console.Write("\n> ");
    string? Input = Console.ReadLine();

    if (string.IsNullOrWhiteSpace(Input))
        continue;

    if (Input.Equals("exit", StringComparison.OrdinalIgnoreCase))
        break;

    // 대화 히스토리에 사용자 입력 추가
    MessageSpan CurrentMessageSpan = AgentSession.Conversation.AddMessageSpan(Input);

    // 에이전트 루프: 도구 실행이 필요하면 API를 반복 호출
    bool bContinue = true;
    while (bContinue)
    {
        // API 요청 파라미터 구성
        MessageCreateParams Parameters = PromptBuilder.Build(AgentSession);

        ApiStreamSpan ApiStreamSpan = new ApiStreamSpan();
        
        await foreach (RawMessageStreamEvent Event in Auth.Client!.Messages.CreateStreaming(Parameters))
        {
            switch (ApiStreamSpan.Process(Event))
            {
                //case ChatEvent.Thinking Think:
                //    Console.Write(Think.Content);
                //    break;
            
                case ChatEvent.Text Txt:
                    Console.Write(Txt.Content);
                    break;
            }
        }
        
        switch (ApiStreamSpan.Complete())
        {
            case ApiStreamSpan.Result.EndSpan { CompletedSpan: { } AssistantSpan }:
            {
                CurrentMessageSpan.AssistantSpans.Add(AssistantSpan);
                bContinue = false;
                
                break;
            }

            case ApiStreamSpan.Result.ExecuteTools { CompletedSpan: { } AssistantSpan, ToolCalls: { } ToolCalls }:
            {
                CurrentMessageSpan.AssistantSpans.Add(AssistantSpan);

                // 도구 실행
                foreach (Block.ToolUse ToolCall in ToolCalls)
                {
                    await foreach (ChatEvent Evt in ToolExecutor.ExecuteAsync(ToolCall, AssistantSpan, AgentSession))
                    {
                        if (Evt is ChatEvent.ToolStart Tool)
                            Console.WriteLine($"\n-- {Tool.Name} : {Tool.Input} 도구 사용 --");
                    }
                }

                // 도구 결과를 포함하여 다음 API 호출로 이어감
                break;
            }

            case ApiStreamSpan.Result.Continue { CompletedSpan: { } AssistantSpan }:
            {
                CurrentMessageSpan.AssistantSpans.Add(AssistantSpan);
                
                // 잘린 응답을 이어서 생성
                break;
            }
        }
    }
    
    Console.WriteLine();
    /*
    // 스트리밍 형식으로 변경
    await foreach (RawMessageStreamEvent Event in Auth.Client!.Messages.CreateStreaming(Parameters))
    {
        // TextDelta : AI가 사용자에게 답변을 주는 메시지
        if(Event.TryPickContentBlockDelta(out RawContentBlockDeltaEvent? delta) && delta.Delta.TryPickText(out TextDelta? text))
            Console.WriteLine(text.Text);
    }*/
}


/* while 문으로 변경하면서 주석처리한 처음 코드
매번 입력 받을거임
MessageCreateParams Parameters = new MessageCreateParams // 메시지를 보내기 위해 필요한 것
{
    Model = "claude-opus-5-5",
    MaxTokens =1024,
    Messages = [new MessageParam() {Role = Role.User, Content ="안녕하세요 자기소개 해주삼"}]
};

Message Response = await Auth.Client!.Messages.Create(Parameters);

foreach (ContentBlock Block in Response.Content)
{
    if(Block.TryPickText(out var Text))
        Console.WriteLine(Text.Text);
}
*/