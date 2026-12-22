using System.Reflection;
using Apps.Braze.Constants;
using Apps.Braze.Models.Content;
using Apps.Braze.Polling;
using Apps.Braze.Polling.Memory;
using Blackbird.Applications.SDK.Blueprints;
using Blackbird.Applications.SDK.Blueprints.Interfaces.CMS;
using Blackbird.Applications.Sdk.Common;
using Blackbird.Applications.Sdk.Common.Authentication;
using Blackbird.Applications.Sdk.Common.Invocation;
using Blackbird.Applications.Sdk.Common.Polling;
using Tests.Braze.Base;

namespace Tests.Braze.Events;

[TestClass]
public class MultiflightEventsTests
{
    private static readonly DateTime LastPoll = new(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc);

    private static InvocationContext CreateContext(FakeApiServer server) => new()
    {
        AuthenticationCredentialsProviders =
        [
            new AuthenticationCredentialsProvider(CredsNames.BaseUrl, server.Url),
            new AuthenticationCredentialsProvider(CredsNames.Key, "key")
        ]
    };

    private static IEnumerable<object[]> PollingEventMethods => typeof(ContentPollingList).Assembly.GetTypes()
        .SelectMany(type => type.GetMethods())
        .Where(method => method.GetCustomAttribute<PollingEventAttribute>() is not null)
        .Select(method => new object[] { method.DeclaringType!, method.Name });

    [TestMethod]
    [DynamicData(nameof(PollingEventMethods))]
    public void PollingEvent_StartsOneFlightPerItem(Type eventList, string methodName)
    {
        var method = eventList.GetMethod(methodName)!;
        var outputType = GetOutputType(method);

        Assert.IsNotNull(method.GetCustomAttribute<MultipleEventsAttribute>());
        Assert.IsTrue(outputType.IsGenericType && outputType.GetGenericTypeDefinition() == typeof(List<>), $"Output is {outputType.Name}");
    }

    [TestMethod]
    [DynamicData(nameof(PollingEventMethods))]
    public async Task PollingEvent_FirstPoll_OnlyStoresBaseline(Type eventList, string methodName)
    {
        using var server = new FakeApiServer(_ => """{"campaigns":[],"canvases":[],"templates":[],"content_blocks":[]}""");
        var method = eventList.GetMethod(methodName)!;
        var arguments = method.GetParameters().Select(p => Activator.CreateInstance(p.ParameterType)).ToArray();

        dynamic poll = method.Invoke(Activator.CreateInstance(eventList, CreateContext(server)), arguments)!;
        var response = await poll;

        Assert.IsFalse((bool)response.FlyBird);
        Assert.IsNotNull((object?)response.Memory);
    }

    [TestMethod]
    public void BlueprintEvent_ReturnsSingleContentItems()
    {
        var method = typeof(ContentPollingList).GetMethod(nameof(ContentPollingList.OnContentCreatedOrUpdatedMultiple))!;
        var blueprint = method.GetCustomAttributesData().Single(x => x.AttributeType == typeof(BlueprintEventDefinitionAttribute));

        Assert.AreEqual(BlueprintEvent.ContentCreatedOrUpdated, (BlueprintEvent)blueprint.ConstructorArguments.Single().Value!);
        Assert.IsTrue(typeof(IDownloadContentInput).IsAssignableFrom(GetOutputType(method).GetGenericArguments().Single()));
    }

    [TestMethod]
    public async Task OnContentUpdated_ReturnsEachUpdatedItemOnce()
    {
        using var server = new FakeApiServer(url => url switch
        {
            _ when url.StartsWith("/campaigns/list") => """
                {"campaigns":[
                    {"id":"campaign","name":"Campaign","is_api_campaign":true,"tags":["tag"],"last_edited":"2026-01-01T11:00:00Z"},
                    {"id":"old","name":"Old","tags":[],"last_edited":"2026-01-01T09:00:00Z"}
                ]}
                """,
            _ when url.StartsWith("/canvas/list") => """{"canvases":[{"id":"canvas","name":"Canvas","tags":[],"last_edited":"2026-01-01T12:00:00Z"}]}""",
            _ => """
                {"content_blocks":[
                    {"content_block_id":"block","name":"Block","tags":[],"last_edited":"2026-01-01T13:00:00Z"},
                    {"content_block_id":"block","name":"Block","tags":[],"last_edited":"2026-01-01T13:00:00Z"}
                ]}
                """
        });
        var request = new PollingEventRequest<DateMemory> { Memory = new DateMemory { LastInteractionDate = LastPoll } };

        var response = await new ContentPollingList(CreateContext(server)).OnContentCreatedOrUpdatedMultiple(request, new PollingContentTypesOptionalFilter());

        Assert.IsTrue(response.FlyBird);
        CollectionAssert.AreEquivalent(
            new[] { ("campaign", "campaign"), ("canvas", "canvas"), ("block", "content_block") },
            response.Result!.Select(item => (item.ContentId, item.ContentType)).ToArray());

        var campaign = response.Result!.Single(item => item.ContentType == "campaign");
        Assert.AreEqual("Campaign", campaign.Name);
        Assert.IsNotNull(campaign.LastEdited);
        Assert.AreEqual("tag", campaign.Tags!.Single());
        Assert.AreEqual(true, campaign.IsApiCampaign);
    }

    [TestMethod]
    public async Task OnCampaignMessageContentUpdated_CampaignWithoutNewTranslations_DoesNotFly()
    {
        using var server = new FakeApiServer(url => url.StartsWith("/campaigns/list")
            ? """{"campaigns":[{"id":"campaign","name":"Campaign","tags":[],"last_edited":"2026-01-01T11:00:00Z"}]}"""
            : """{"messages":{}}""");
        var request = new PollingEventRequest<CampaignMessageMemory> { Memory = new CampaignMessageMemory { LastInteractionDate = LastPoll } };

        var response = await new PollingList(CreateContext(server)).OnCampaignMessageContentUpdated(request, new PollingCampaignMessageContentRequest());

        Assert.IsFalse(response.FlyBird);
    }

    private static Type GetOutputType(MethodInfo method) =>
        method.ReturnType.GetGenericArguments().Single().GetGenericArguments().Last();
}
