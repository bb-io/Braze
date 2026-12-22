using Apps.Braze.Dtos;
using Apps.Braze.Models.Campaigns;
using Apps.Braze.Models.Canvas;
using Apps.Braze.Models.General;
using Apps.Braze.Polling.Memory;
using Blackbird.Applications.Sdk.Common;
using Blackbird.Applications.Sdk.Common.Exceptions;
using Blackbird.Applications.Sdk.Common.Invocation;
using Blackbird.Applications.Sdk.Common.Polling;
using Newtonsoft.Json;
using RestSharp;
using System.Security.Cryptography;
using System.Text;

namespace Apps.Braze.Polling;

[PollingEventList]
public class PollingList(InvocationContext invocationContext) : Invocable(invocationContext)
{
    [PollingEvent("On canvas updated", Description = "Triggers when a canvas is updated. Each canvas starts its own flight"), MultipleEvents]
    public async Task<PollingEventResponse<DateMemory, List<CanvasDto>>> OnCanvasUpdated(
        PollingEventRequest<DateMemory> request)
    {
        try
        {
            return await HandleCanvasUpdatedPolling(request);
        }
        catch (Exception e)
        {
            InvocationContext.Logger?.LogError($"BrazeOnCanvasUpdated: {e.Message}; StackTrace: {e.StackTrace}", []);
            throw;
        }
    }

    [PollingEvent("On campaign updated", Description = "Triggers when a campaign is updated. Each campaign starts its own flight"), MultipleEvents]
    public async Task<PollingEventResponse<DateMemory, List<ListCampaign>>> OnCampaignUpdated(PollingEventRequest<DateMemory> request)
    {
        try
        {
            return await HandleCampaignUpdatedPolling(request);
        }
        catch (Exception e)
        {
            InvocationContext.Logger?.LogError($"BrazeOnCampaignUpdated: {e.Message}; StackTrace: {e.StackTrace}", []);
            throw;
        }
    }

    [PollingEvent("On campaign message tag added", Description = "Triggers when a campaign with one of the specified tags is updated. Each campaign starts its own flight"), MultipleEvents]
    public async Task<PollingEventResponse<DateMemory, List<ListCampaign>>> OnCampaignTagAdded(
        PollingEventRequest<DateMemory> request,
        [PollingEventParameter] PollingCampaignRequest input)
    {
        try
        {
            return await HandleCampaignTagPolling(request, input);
        }
        catch (Exception e)
        {
            InvocationContext.Logger?.LogError($"BrazeOnCampaignTagAdded: {e.Message}; StackTrace: {e.StackTrace}", []);
            throw;
        }
    }

    [PollingEvent("On campaign message translation added or updated",
        Description = "Triggers when a translation of a campaign message is added or updated. Each message starts its own flight"), MultipleEvents]
    public async Task<PollingEventResponse<CampaignMessageMemory, List<ListCampaignMessageDto>>>
        OnCampaignMessageContentUpdated(
            PollingEventRequest<CampaignMessageMemory> request,
            [PollingEventParameter] PollingCampaignMessageContentRequest input)
    {
        try
        {
            return await HandleCampaignMessageContentPolling(request, input);
        }
        catch (Exception e)
        {
            InvocationContext.Logger?.LogError($"BrazeOnCampaignMessageContentUpdated: {e.Message}; StackTrace: {e.StackTrace}", []);
            throw;
        }
    }

    [PollingEvent("On email template tag added", Description = "Triggers when an email template with one of the specified tags is updated. Each email template starts its own flight"), MultipleEvents]
    public async Task<PollingEventResponse<DateMemory, List<ListTemplate>>> OnEmailTemplateTagAdded(
        PollingEventRequest<DateMemory> request,
        [PollingEventParameter] PollingEmailTemplateRequest input)
    {
        try
        {
            return await HandleEmailTemplateTagPolling(request, input);
        }
        catch (Exception e)
        {
            InvocationContext.Logger?.LogError($"BrazeOnEmailTemplateTagAdded: {e.Message}; StackTrace: {e.StackTrace}", []);
            throw;
        }
    }

    [PollingEvent("On canvas message tag added", Description = "Triggers when a canvas with one of the specified tags is updated. Each canvas starts its own flight"), MultipleEvents]
    public Task<PollingEventResponse<DateMemory, List<CanvasDto>>> OnCanvasTagAdded(
        PollingEventRequest<DateMemory> request,
        [PollingEventParameter] PollingCanvasRequest input)
    {
        try
        {
            return HandleCanvasTagPolling(request, input);
        }
        catch (Exception e)
        {
            InvocationContext.Logger?.LogError($"BrazeOnCanvasTagAdded: {e.Message}; StackTrace: {e.StackTrace}", []);
            throw;
        }
    }
    
    private async Task<PollingEventResponse<DateMemory, List<CanvasDto>>> HandleCanvasTagPolling(
        PollingEventRequest<DateMemory> request,
        PollingCanvasRequest input)
    {
        var rest = new RestRequest("/canvas/list", Method.Get);
        if (request.Memory != null)
        {
            rest.AddQueryParameter(
                "last_edit.time[gt]",
                request.Memory.LastInteractionDate.ToString("o"));
        }

        var listResponse = await Client.ExecuteWithErrorHandling<CanvasListDto>(rest);
        var canvases = listResponse.Canvases.ToList();

        if (!string.IsNullOrEmpty(input.CanvasId))
        {
            canvases = canvases
                .Where(c => string.Equals(c.Id, input.CanvasId, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        if (input.Tags != null && input.Tags.Any())
        {
            var required = new HashSet<string>(input.Tags, StringComparer.OrdinalIgnoreCase);
            canvases = canvases
                .Where(c => c.Tags != null
                            && required.Any(rt => c.Tags.Any(t =>
                                string.Equals(t, rt, StringComparison.OrdinalIgnoreCase))))
                .ToList();
        }

        if (!canvases.Any())
        {
            if (request.Memory == null)
            {
                return new PollingEventResponse<DateMemory, List<CanvasDto>>
                {
                    FlyBird = false,
                    Memory = new DateMemory
                    {
                        LastInteractionDate = DateTime.UtcNow
                    }
                };
            }

            return new PollingEventResponse<DateMemory, List<CanvasDto>>
            {
                FlyBird = false,
                Memory = request.Memory
            };
        }

        if (request.Memory == null)
        {
            var maxDate = canvases.Max(c => c.LastEdited);
            return new PollingEventResponse<DateMemory, List<CanvasDto>>
            {
                FlyBird = false,
                Memory = new DateMemory
                {
                    LastInteractionDate = maxDate
                }
            };
        }

        var updated = canvases
            .Where(c => c.LastEdited > request.Memory.LastInteractionDate)
            .ToList();

        if (!updated.Any())
        {
            return new PollingEventResponse<DateMemory, List<CanvasDto>>
            {
                FlyBird = false,
                Memory = request.Memory
            };
        }

        var newMax = updated.Max(c => c.LastEdited);
        request.Memory.LastInteractionDate = newMax;

        return new PollingEventResponse<DateMemory, List<CanvasDto>>
        {
            FlyBird = true,
            Memory = request.Memory,
            Result = updated
        };
    }


    private async Task<PollingEventResponse<DateMemory, List<ListCampaign>>> HandleCampaignTagPolling(
        PollingEventRequest<DateMemory> request,
        PollingCampaignRequest input)
    {
        var allCampaigns = new List<ListCampaign>();
        int page = 0;
        bool hasMore = true;

        while (hasMore)
        {
            var restRequest = new RestRequest("/campaigns/list", Method.Get);
            restRequest.AddQueryParameter("page", page.ToString());

            if (request.Memory != null)
            {
                restRequest.AddQueryParameter(
                    "last_edit.time[gt]",
                    request.Memory.LastInteractionDate.ToString("o"));
            }

            var listResponse = await Client.ExecuteWithErrorHandling<CampaignListDto>(restRequest);
            var campaigns = listResponse.Campaigns.ToList();

            if (campaigns.Any())
            {
                allCampaigns.AddRange(campaigns);
                page++;
            }
            else
            {
                hasMore = false;
            }
        }

        if (!string.IsNullOrEmpty(input.CampaignId))
        {
            allCampaigns = allCampaigns
                .Where(c => string.Equals(c.Id, input.CampaignId, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        if (input.Tags != null && input.Tags.Any())
        {
            var requiredTags = new HashSet<string>(input.Tags, StringComparer.OrdinalIgnoreCase);
            allCampaigns = allCampaigns
                .Where(c => c.Tags != null
                            && requiredTags.Any(rt =>
                                c.Tags.Any(t => string.Equals(t, rt, StringComparison.OrdinalIgnoreCase))))
                .ToList();
        }

        if (!allCampaigns.Any())
        {
            if (request.Memory == null)
            {
                return new PollingEventResponse<DateMemory, List<ListCampaign>>
                {
                    FlyBird = false,
                    Memory = new DateMemory { LastInteractionDate = DateTime.UtcNow }
                };
            }

            return new PollingEventResponse<DateMemory, List<ListCampaign>>
            {
                FlyBird = false,
                Memory = request.Memory
            };
        }

        if (request.Memory == null)
        {
            var maxDate = allCampaigns.Max(c => c.LastEdited);
            return new PollingEventResponse<DateMemory, List<ListCampaign>>
            {
                FlyBird = false,
                Memory = new DateMemory { LastInteractionDate = maxDate }
            };
        }

        var updated = allCampaigns
            .Where(c => c.LastEdited > request.Memory.LastInteractionDate)
            .DistinctBy(c => c.Id)
            .ToList();

        if (!updated.Any())
        {
            return new PollingEventResponse<DateMemory, List<ListCampaign>>
            {
                FlyBird = false,
                Memory = request.Memory
            };
        }

        // Does it make sense to set it to max of all or max of updated only? This is a polling event that triggers every 5 minutes
        request.Memory.LastInteractionDate = updated.Max(c => c.LastEdited);
        return new PollingEventResponse<DateMemory, List<ListCampaign>>
        {
            FlyBird = true,
            Memory = request.Memory,
            Result = updated
        };
    }


    private async Task<PollingEventResponse<CampaignMessageMemory, List<ListCampaignMessageDto>>> HandleCampaignMessageContentPolling(
        PollingEventRequest<CampaignMessageMemory> request,
        PollingCampaignMessageContentRequest input)
    {
        var restRequest = new RestRequest("/campaigns/list", Method.Get);
        if (request.Memory != null)
            restRequest.AddQueryParameter("last_edit.time[gt]", request.Memory.LastInteractionDate.ToString("o"));

        var response = await Client.ExecuteWithErrorHandling<CampaignListDto>(restRequest);
        var campaigns = response.Campaigns.ToList();

        if (input.Tags != null && input.Tags.Any())
        {
            var requiredTags = new HashSet<string>(input.Tags, StringComparer.OrdinalIgnoreCase);
            campaigns = campaigns
                .Where(c => c.Tags?.Intersect(requiredTags, StringComparer.OrdinalIgnoreCase).Any() ?? false)
                .ToList();
        }

        if (campaigns.Count == 0)
        {
            var memory = request.Memory ?? new CampaignMessageMemory { LastInteractionDate = DateTime.UtcNow };

            return new PollingEventResponse<CampaignMessageMemory, List<ListCampaignMessageDto>>
            {
                FlyBird = false,
                Memory = memory
            };
        }

        // This is a first run: initialize memory and return early
        if (request.Memory == null)
        {
            var maxDate = campaigns.Max(c => c.LastEdited);
            return new PollingEventResponse<CampaignMessageMemory, List<ListCampaignMessageDto>>
            {
                FlyBird = false,
                Memory = new CampaignMessageMemory { LastInteractionDate = maxDate }
            };
        }

        var updatedCampaigns = campaigns
            .Where(c => c.LastEdited > request.Memory.LastInteractionDate)
            .ToList();

        if (updatedCampaigns.Count == 0)
        {
            return new PollingEventResponse<CampaignMessageMemory, List<ListCampaignMessageDto>>
            {
                FlyBird = false,
                Memory = request.Memory
            };
        }

        var updatedMessages = new List<ListCampaignMessageDto>();
        var lastInteractionDate = updatedCampaigns.Max(c => c.LastEdited);
        var currentTime = DateTime.UtcNow;

        // For each updated campaign, fetch translations, convert to json and hash that json
        // Event will fly only with messages that are not already in memory by comparing their hashes
        foreach (var campaign in updatedCampaigns)
        {
            var campaignRequest = new RestRequest("/campaigns/details");
            campaignRequest.AddQueryParameter("campaign_id", campaign.Id);
            var campaignDetails = await Client.ExecuteWithErrorHandling<CampaignDto>(campaignRequest);

            foreach (var message in campaignDetails.MessageVariations)
            {
                var translationRequest = new RestRequest("/campaigns/translations", Method.Get);
                translationRequest.AddQueryParameter("campaign_id", campaign.Id);
                translationRequest.AddQueryParameter("message_variation_id", message.Id);

                TranslationsDto translationResponse;
                try
                {
                    translationResponse = await Client.ExecuteWithErrorHandling<TranslationsDto>(translationRequest);
                }
                catch (PluginApplicationException ex)
                    when (ex.Message.Contains("This message does not have multi-language setup")
                          || ex.Message.Contains("Duplicate translation IDs"))
                {
                    continue;
                }

                var localeVariant = translationResponse.Translations.FirstOrDefault(x => x.Locale.LocaleKey == input.Locale);
                if (localeVariant == null)
                {
                    continue;
                }

                var identifier = new CampaignMessageIdentifier
                {
                    CampaignId = campaign.Id,
                    MessageVariationId = message.Id
                };

                var representation = new JsonFileRepresentation<CampaignMessageIdentifier> { Meta = identifier, TranslationMap = localeVariant.TranslationMap };
                var messageJson = JsonConvert.SerializeObject(representation, Formatting.Indented);
                var messageJsonBytes = Encoding.UTF8.GetBytes(messageJson);

                var messageHash = SHA512.HashData(messageJsonBytes);
                var messageHex = Convert.ToHexString(messageHash);

                if (request.Memory.CampaignMessages.TryAdd(messageHex, currentTime))
                {
                    var messageForList = new MessageListDto
                    {
                        Id = message.Id,
                        Name = message.Name,
                        Channel = message.Channel,
                    };
                    updatedMessages.Add(new ListCampaignMessageDto { Message = messageForList, Campaign = campaign });
                }  
            }
        }

        // Remove messages older than a year from memory
        foreach (var memorizedMessage in request.Memory.CampaignMessages)
        {
            if (memorizedMessage.Value.AddYears(1) < currentTime)
            {
                request.Memory.CampaignMessages.Remove(memorizedMessage.Key);
            }
        }

        request.Memory.LastInteractionDate = lastInteractionDate;
        return new PollingEventResponse<CampaignMessageMemory, List<ListCampaignMessageDto>>
        {
            FlyBird = updatedMessages.Count > 0,
            Memory = request.Memory,
            Result = updatedMessages
        };
    }


    private async Task<PollingEventResponse<DateMemory, List<ListTemplate>>> HandleEmailTemplateTagPolling(
        PollingEventRequest<DateMemory> request,
        PollingEmailTemplateRequest input)
    {
        var restRequest = new RestRequest("/templates/email/list");
        if (request.Memory != null)
        {
            restRequest.AddQueryParameter(
                "modified_after",
                request.Memory.LastInteractionDate.ToString("o"));
        }

        var listResponse = await Client.ExecuteWithErrorHandling<EmailTemplateListDto>(restRequest);
        var templates = listResponse.Templates.ToList();

        if (!string.IsNullOrEmpty(input.EmailTemplateId))
        {
            templates = templates
                .Where(c => string.Equals(c.Id, input.EmailTemplateId, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        if (input.Tags != null && input.Tags.Any())
        {
            var requiredTags = new HashSet<string>(input.Tags, StringComparer.OrdinalIgnoreCase);
            templates = templates
                .Where(c => c.Tags != null
                            && requiredTags.Any(rt =>
                                c.Tags.Any(t => string.Equals(t, rt, StringComparison.OrdinalIgnoreCase))))
                .ToList();
        }

        if (!templates.Any())
        {
            if (request.Memory == null)
            {
                return new PollingEventResponse<DateMemory, List<ListTemplate>>
                {
                    FlyBird = false,
                    Memory = new DateMemory { LastInteractionDate = DateTime.UtcNow }
                };
            }

            return new PollingEventResponse<DateMemory, List<ListTemplate>>
            {
                FlyBird = false,
                Memory = request.Memory
            };
        }

        if (request.Memory == null)
        {
            var maxDate = templates.Max(c => c.UpdatedAt);
            return new PollingEventResponse<DateMemory, List<ListTemplate>>
            {
                FlyBird = false,
                Memory = new DateMemory { LastInteractionDate = maxDate }
            };
        }

        var updated = templates
            .Where(c => c.UpdatedAt > request.Memory.LastInteractionDate)
            .ToList();

        if (!updated.Any())
        {
            return new PollingEventResponse<DateMemory, List<ListTemplate>>
            {
                FlyBird = false,
                Memory = request.Memory
            };
        }

        request.Memory.LastInteractionDate = updated.Max(c => c.UpdatedAt);
        return new PollingEventResponse<DateMemory, List<ListTemplate>>
        {
            FlyBird = true,
            Memory = request.Memory,
            Result = updated
        };
    }

    private async Task<PollingEventResponse<DateMemory, List<CanvasDto>>> HandleCanvasUpdatedPolling(
        PollingEventRequest<DateMemory> request)
    {
        var restRequest = new RestRequest("/canvas/list", Method.Get);

        if (request.Memory != null)
        {
            restRequest.AddQueryParameter(
                "last_edit.time[gt]",
                request.Memory.LastInteractionDate.ToString("o")
            );
        }

        var response = await Client.ExecuteWithErrorHandling<CanvasListDto>(restRequest);
        var allCanvases = response.Canvases.ToArray();

        if (request.Memory == null)
        {
            var maxDate = allCanvases.Any()
                ? allCanvases.Max(c => c.LastEdited)
                : DateTime.UtcNow;

            return new PollingEventResponse<DateMemory, List<CanvasDto>>
            {
                FlyBird = false,
                Memory = new DateMemory { LastInteractionDate = maxDate }
            };
        }

        var newCanvases = allCanvases
            .Where(c => c.LastEdited > request.Memory.LastInteractionDate)
            .ToList();

        if (newCanvases.Any())
        {
            var newMax = newCanvases.Max(c => c.LastEdited);
            request.Memory.LastInteractionDate = newMax;

            return new PollingEventResponse<DateMemory, List<CanvasDto>>
            {
                FlyBird = true,
                Memory = request.Memory,
                Result = newCanvases
            };
        }

        return new PollingEventResponse<DateMemory, List<CanvasDto>>
        {
            FlyBird = false,
            Memory = request.Memory
        };
    }

    private async Task<PollingEventResponse<DateMemory, List<ListCampaign>>> HandleCampaignUpdatedPolling(
        PollingEventRequest<DateMemory> request)
    {
        var restRequest = new RestRequest("/campaigns/list", Method.Get);
        if (request.Memory != null)
            restRequest.AddQueryParameter("last_edit.time[gt]", request.Memory.LastInteractionDate.ToString("o"));

        var response = await Client.ExecuteWithErrorHandling<CampaignListDto>(restRequest);
        var all = response.Campaigns.ToArray();

        if (request.Memory == null)
        {
            var max = all.Any() ? all.Max(c => c.LastEdited) : DateTime.UtcNow;
            return new PollingEventResponse<DateMemory, List<ListCampaign>>
            {
                FlyBird = false,
                Memory = new DateMemory { LastInteractionDate = max }
            };
        }

        var news = all.Where(c => c.LastEdited > request.Memory.LastInteractionDate).ToList();
        if (news.Any())
        {
            var max = news.Max(c => c.LastEdited);
            request.Memory.LastInteractionDate = max;
            return new PollingEventResponse<DateMemory, List<ListCampaign>>
            {
                FlyBird = true,
                Memory = request.Memory,
                Result = news
            };
        }

        return new PollingEventResponse<DateMemory, List<ListCampaign>>
        {
            FlyBird = false,
            Memory = request.Memory
        };
    }
}