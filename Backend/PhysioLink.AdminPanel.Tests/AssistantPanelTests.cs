using System.Net;
using System.Text.Json;

namespace PhysioLink.AdminPanel.Tests;

// The assistant panel in the layout, and the action it posts to. The panel only
// forwards: the API answers as the unlocked profile.
public class AssistantPanelTests
{
    private const string ApiPath = "admin/assistant/messages";
    private const string ApiKey = "POST /api/v1/" + ApiPath;
    private const string ClinicGet = "GET /api/v1/admin/settings/clinic";
    private const string SwitchPath = "admin/settings/clinic/assistant";

    private static object Clinic(bool assistantEnabled) => new
    {
        name = "Test Clinic", address = "Street", phoneNumber = "+970599000000", email = "a@b.test",
        hasLogo = false, openHour = 8, closeHour = 18, assistantEnabled
    };

    [Theory]
    [InlineData("Owner")]
    [InlineData("Therapist")]
    public async Task An_unlocked_profile_has_the_assistant_on_its_pages(string role)
    {
        using var panel = await Panel.UnlockedAsync(role);
        panel.Api.Bodies[ClinicGet] = Clinic(assistantEnabled: true);

        var html = await panel.Browser.GetStringAsync("/Patients");

        Assert.Contains("id=\"plAssistantToggle\"", html);
        Assert.Contains("id=\"plAssistant\"", html);
        Assert.Contains("/js/assistant.js", html);
    }

    [Fact]
    public async Task The_profile_picker_and_the_temporary_secret_page_have_no_assistant()
    {
        using var picker = new Panel();
        picker.Api.Bodies[ClinicGet] = Clinic(assistantEnabled: true);
        await picker.LoginAsync();
        Assert.DoesNotContain("plAssistant", await picker.Browser.GetStringAsync("/profiles"));

        using var temporary = await Panel.UnlockedAsync("Therapist", temporary: true);
        temporary.Api.Bodies[ClinicGet] = Clinic(assistantEnabled: true);
        Assert.DoesNotContain("plAssistant", await temporary.Browser.GetStringAsync("/profiles/change-secret"));
    }

    [Theory]
    [InlineData("Owner")]
    [InlineData("Therapist")]
    public async Task With_the_switch_off_there_is_no_assistant(string role)
    {
        using var panel = await Panel.UnlockedAsync(role);
        panel.Api.Bodies[ClinicGet] = Clinic(assistantEnabled: false);

        var html = await panel.Browser.GetStringAsync("/Patients");

        Assert.DoesNotContain("plAssistant", html);
        Assert.DoesNotContain("/js/assistant.js", html);
    }

    [Fact]
    public async Task The_switch_is_asked_once_a_minute_not_on_every_page()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Bodies[ClinicGet] = Clinic(assistantEnabled: true);

        // Not /Appointments: the calendar reads the clinic's hours from the same place.
        await panel.Browser.GetStringAsync("/Patients");
        await panel.Browser.GetStringAsync("/Appointments/History");
        await panel.Browser.GetStringAsync("/Exercises");

        Assert.Single(panel.Api.Calls("admin/settings/clinic"));
    }

    [Fact]
    public async Task The_owner_sees_the_switch_on_settings_and_turning_it_on_shows_the_button_at_once()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        panel.Api.Bodies[ClinicGet] = Clinic(assistantEnabled: false);

        var settings = await panel.Browser.GetStringAsync("/Settings");
        Assert.Contains("id=\"assistantSwitch\"", settings);
        Assert.Contains("aria-checked=\"false\"", settings);
        Assert.DoesNotContain("plAssistantToggle", settings);

        panel.Api.Bodies[ClinicGet] = Clinic(assistantEnabled: true);
        var response = await panel.PostAsync("/Settings", "/Settings/UpdateAssistant", ("enabled", "true"));

        Assert.Equal("/Settings", response.Location());
        Assert.Contains("\"enabled\":true", Assert.Single(panel.Api.Calls(SwitchPath)).Body);
        // Not a minute later: the owner's own cached answer was dropped.
        var after = await panel.Browser.GetStringAsync("/Settings");
        Assert.Contains("id=\"plAssistantToggle\"", after);
        Assert.Contains("aria-checked=\"true\"", after);
        Assert.Contains("Sina is on.", after);
    }

    [Fact]
    public async Task A_therapist_cannot_change_the_switch()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        await panel.PostAsync("/Patients", "/Settings/UpdateAssistant", ("enabled", "true"));

        Assert.Empty(panel.Api.Calls(SwitchPath));
        Assert.DoesNotContain("assistantSwitch", await panel.Browser.GetStringAsync("/Settings/Pin"));
    }

    [Fact]
    public async Task A_question_goes_to_the_api_with_the_profiles_token_and_the_reply_comes_back()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Bodies[ApiKey] = new { text = "You have 3 appointments today.", toolsUsed = new[] { "get_appointments" } };

        var response = await panel.AskAssistantAsync("  How many appointments today?  ");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("You have 3 appointments today.", json.RootElement.GetProperty("text").GetString());

        var call = Assert.Single(panel.Api.Calls(ApiPath));
        Assert.Contains("profile|Therapist", call.Token);
        using var sent = JsonDocument.Parse(call.Body);
        Assert.Equal("How many appointments today?", sent.RootElement.GetProperty("message").GetString());
    }

    [Fact]
    public async Task The_chat_so_far_goes_to_the_api_and_the_text_to_keep_comes_back()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Bodies[ApiKey] = new
        {
            text = "Tomorrow you have 2.", toolsUsed = Array.Empty<string>(), proposals = Array.Empty<object>(),
            historyText = "Tomorrow you have 2. [Cards shown: none]"
        };
        var history = new[]
        {
            new { role = "user", text = "How many appointments today?" },
            new { role = "assistant", text = "You have 3 today." }
        };

        var response = await panel.PostJsonAsync("/Assistant/Send", new { message = "and tomorrow?", history });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Tomorrow you have 2. [Cards shown: none]", json.RootElement.GetProperty("historyText").GetString());
        using var sent = JsonDocument.Parse(Assert.Single(panel.Api.Calls(ApiPath)).Body);
        var turns = sent.RootElement.GetProperty("history").EnumerateArray().ToList();
        Assert.Equal(["user", "assistant"], turns.Select(t => t.GetProperty("role").GetString()));
        Assert.Equal("You have 3 today.", turns[1].GetProperty("text").GetString());
    }

    [Fact]
    public async Task Without_a_history_text_from_the_api_the_script_keeps_the_answer()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Bodies[ApiKey] = new { text = "You have 3 today.", toolsUsed = Array.Empty<string>() };

        var response = await panel.AskAssistantAsync("How many today?");

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("You have 3 today.", json.RootElement.GetProperty("historyText").GetString());
        using var sent = JsonDocument.Parse(Assert.Single(panel.Api.Calls(ApiPath)).Body);
        Assert.Equal(0, sent.RootElement.GetProperty("history").GetArrayLength());
    }

    [Fact]
    public async Task An_oversized_chat_never_reaches_the_api()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        var history = Enumerable.Range(0, 6)
            .SelectMany(_ => new[] { new { role = "user", text = "q" }, new { role = "assistant", text = "a" } });

        var response = await panel.PostJsonAsync("/Assistant/Send", new { message = "and tomorrow?", history });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(panel.Api.Calls(ApiPath));
    }

    [Fact]
    public async Task The_welcome_says_nothing_changes_without_a_confirm_and_offers_the_new_prompts()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Bodies[ClinicGet] = Clinic(assistantEnabled: true);

        var html = await panel.Browser.GetStringAsync("/Patients");

        Assert.Contains("Nothing changes until you confirm it.", html);
        Assert.Contains("Any appointment requests?", html);
        Assert.Contains("Add an opening on Thursday at 12", html);
    }

    // Voice is the browser's own speech recognition: the script shows the mic only where
    // the browser has it, and what was said goes in the box, never straight to the API.
    [Fact]
    public async Task The_mic_starts_hidden_and_the_pane_has_its_labels()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Bodies[ClinicGet] = Clinic(assistantEnabled: true);

        var html = await panel.Browser.GetStringAsync("/Patients");

        Assert.Matches("id=\"plAssistantMic\"[^>]*hidden", html);
        Assert.Matches("id=\"plAssistantVoiceLang\"[^>]*hidden", html);
        Assert.Contains("id=\"plAssistantVoiceStatus\"", html);
        Assert.Contains("data-voice-denied=\"Allow the microphone for this site to talk to Sina.\"", html);
        Assert.Contains("data-voice-ar=\"Speaking Arabic. Switch to English\"", html);
    }

    private const string SpeechPath = "admin/assistant/speech";

    // Without a voice in the API the script gets no URL and uses the browser's own voice.
    [Theory]
    [InlineData("Speechify", "computer-generated by Speechify")]
    [InlineData("Microsoft Azure", "computer-generated by Microsoft Azure")]
    [InlineData(null, "computer-generated by the browser")]
    public async Task The_pane_and_settings_say_where_the_voice_comes_from(string? assistantVoiceProvider, string said)
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        panel.Api.Bodies[ClinicGet] = new
        {
            name = "Test Clinic", address = "Street", phoneNumber = "+970599000000", email = "a@b.test",
            hasLogo = false, openHour = 8, closeHour = 18, assistantEnabled = true,
            assistantSpeaks = assistantVoiceProvider != null, assistantVoiceProvider
        };

        var html = await panel.Browser.GetStringAsync("/Patients");
        var settings = await panel.Browser.GetStringAsync("/Settings");

        // Hidden until the script knows there is a voice.
        Assert.Matches("id=\"plAssistantSpeaker\"[^>]*hidden", html);
        Assert.Equal(assistantVoiceProvider != null, html.Contains("data-speak-url=\"/Assistant/Speak\""));
        Assert.Contains(said, settings);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(settings, "own voice is computer-generated"));
    }

    [Fact]
    public async Task An_answer_read_aloud_comes_back_as_audio_that_is_not_kept()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Bodies["POST /api/v1/" + SpeechPath] = "sound";

        var response = await panel.PostJsonAsync("/Assistant/Speak", new { text = " You have 3 today. " });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("audio/mpeg", response.Content.Headers.ContentType!.MediaType);
        Assert.True(response.Headers.CacheControl!.NoStore);
        Assert.Contains("sound", await response.Content.ReadAsStringAsync());
        var call = Assert.Single(panel.Api.Calls(SpeechPath));
        Assert.Contains("profile|Therapist", call.Token);
        Assert.Contains("You have 3 today.", call.Body);
    }

    [Fact]
    public async Task Without_a_voice_or_words_the_script_is_told()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Status["POST /api/v1/" + SpeechPath] = HttpStatusCode.ServiceUnavailable;

        var failed = await panel.PostJsonAsync("/Assistant/Speak", new { text = "Hello" });
        var empty = await panel.PostJsonAsync("/Assistant/Speak", new { text = " " });

        Assert.Equal(HttpStatusCode.BadGateway, failed.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Single(panel.Api.Calls(SpeechPath));
    }

    // The script answers an open card when "confirm" or "cancel" is all that was said.
    [Theory]
    [InlineData("en", "Say “{0}” or “{1}”.")]
    [InlineData("ar-PS", "قل «{0}» أو «{1}».")]
    public async Task The_pane_says_which_words_answer_a_card(string culture, string expected)
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Bodies[ClinicGet] = Clinic(assistantEnabled: true);

        await panel.PostAsync("/Settings/Language", "/Language/Set", ("culture", culture));
        var html = WebUtility.HtmlDecode(await panel.Browser.GetStringAsync("/Patients"));

        Assert.Contains($"data-voice-say=\"{expected}\"", html);
        Assert.Contains("data-voice-several=", html);
        Assert.Contains("data-voice-press-and-say=", html);
    }

    [Fact]
    public async Task Settings_says_who_turns_speech_into_text()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        panel.Api.Bodies[ClinicGet] = Clinic(assistantEnabled: true);

        var settings = await panel.Browser.GetStringAsync("/Settings");

        Assert.Contains("Spoken questions are turned into text by the browser", settings);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public async Task An_api_failure_is_a_message_the_panel_can_show(HttpStatusCode status)
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        panel.Api.Status[ApiKey] = status;

        var response = await panel.AskAssistantAsync("How many appointments today?");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Contains("Something went wrong. Please try again.", await response.Content.ReadAsStringAsync());
    }

    // The refusals a person can act on get their own words, not "Something went wrong".
    [Fact]
    public async Task The_clinics_daily_cap_says_to_try_again_tomorrow()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Replies[ApiKey] = (HttpStatusCode.TooManyRequests, new { message = "x", code = "assistant_daily_limit" });

        var response = await panel.AskAssistantAsync("How many appointments today?");

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Contains("Try again tomorrow.", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Too_many_questions_in_a_minute_says_to_wait()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Status[ApiKey] = HttpStatusCode.TooManyRequests;   // the rate limiter: no body

        var response = await panel.AskAssistantAsync("How many appointments today?");

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Contains("a lot of questions in a minute", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Sina_turned_off_after_the_page_opened_says_so()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Replies[ApiKey] = (HttpStatusCode.Forbidden, new { message = "x", code = "assistant_disabled" });

        var response = await panel.AskAssistantAsync("How many appointments today?");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("Sina is turned off for this clinic.", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("too long")]
    public async Task An_empty_or_too_long_message_never_reaches_the_api(string? message)
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        if (message == "too long") message = new string('a', 2001);

        var response = await panel.AskAssistantAsync(message);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(panel.Api.Calls(ApiPath));
    }

    [Fact]
    public async Task A_dead_profile_session_answers_401_so_the_script_can_reload()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        var response = await panel.AskAssistantAsync("Hello", afterPage: () => panel.Api.End("profile"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Without_the_anti_forgery_token_nothing_is_sent()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        var response = await panel.Browser.PostAsync("/Assistant/Send",
            System.Net.Http.Json.JsonContent.Create(new { message = "Hello" }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(panel.Api.Calls(ApiPath));
    }

    // ── Proposal cards (task 7) ─────────────────────────────────────────────

    private static readonly Guid PatientId = Guid.NewGuid();
    private static readonly Guid ExerciseId = Guid.NewGuid();
    private static string AssignPath => $"admin/patients/{PatientId}/assignments";

    private static object Card(int sets = 3, int reps = 10, int perWeek = 3, int minutes = 30) => new
    {
        patientId = PatientId, exerciseId = ExerciseId, therapistName = "Mayra Handal",
        sets, reps, frequencyPerWeek = perWeek, durationMinutes = minutes, frequencyPerDay = (int?)null
    };

    [Fact]
    public async Task A_reply_with_a_proposal_hands_the_card_to_the_script_and_saves_nothing()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Bodies[ApiKey] = new
        {
            text = "The card is ready to check.",
            toolsUsed = new[] { "propose_assignment" },
            proposals = new[]
            {
                new
                {
                    kind = "assignment", patientId = PatientId, patientName = "Ahmad Saleh", therapistName = "Mayra Handal",
                    exerciseId = ExerciseId, exerciseName = "Squat", sets = 3, reps = 10, durationMinutes = 30,
                    frequencyPerWeek = 3, frequencyPerDay = (int?)null
                }
            }
        };

        var response = await panel.AskAssistantAsync("assign squats 3x10 to Ahmad");

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var card = Assert.Single(json.RootElement.GetProperty("proposals").EnumerateArray().ToList());
        Assert.Equal("assignment", card.GetProperty("kind").GetString());
        Assert.Equal("Squat", card.GetProperty("exerciseName").GetString());
        Assert.Empty(panel.Api.Calls(AssignPath));
    }

    [Fact]
    public async Task The_pane_has_the_cards_labels_and_where_confirm_posts()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Bodies[ClinicGet] = Clinic(assistantEnabled: true);

        var html = await panel.Browser.GetStringAsync("/Patients");

        Assert.Contains("data-assign-url=\"/Assistant/Assign\"", html);
        Assert.Contains("data-assign-to=\"Assign to {0}\"", html);
    }

    [Theory]
    [InlineData("Therapist")]
    [InlineData("Owner")]
    public async Task Confirm_assigns_through_the_same_api_call_as_the_patient_page(string role)
    {
        using var panel = await Panel.UnlockedAsync(role);

        var response = await panel.PostJsonAsync("/Assistant/Assign", Card(sets: 4, reps: 8, perWeek: 5));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains($"/Patients/Detail/{PatientId}", await response.Content.ReadAsStringAsync());
        var call = Assert.Single(panel.Api.Calls(AssignPath));
        Assert.Contains($"profile|{role}", call.Token);
        using var sent = JsonDocument.Parse(call.Body);
        Assert.Equal(ExerciseId, sent.RootElement.GetProperty("exerciseId").GetGuid());
        Assert.Equal("Mayra Handal", sent.RootElement.GetProperty("therapistName").GetString());
        Assert.Equal(4, sent.RootElement.GetProperty("sets").GetInt32());
        Assert.Equal(8, sent.RootElement.GetProperty("reps").GetInt32());
        Assert.Equal(5, sent.RootElement.GetProperty("frequencyPerWeek").GetInt32());
        Assert.Equal(30, sent.RootElement.GetProperty("durationMinutes").GetInt32());
    }

    [Theory]
    [InlineData(0, 10, 3, 30)]
    [InlineData(21, 10, 3, 30)]
    [InlineData(3, 101, 3, 30)]
    [InlineData(3, 10, 8, 30)]
    [InlineData(3, 10, 3, 121)]
    public async Task Numbers_outside_the_limits_never_reach_the_api(int sets, int reps, int perWeek, int minutes)
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        var response = await panel.PostJsonAsync("/Assistant/Assign", Card(sets, reps, perWeek, minutes));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Check the numbers and try again.", await response.Content.ReadAsStringAsync());
        Assert.Empty(panel.Api.Calls(AssignPath));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]   // the patient is no longer theirs, or the exercise was removed
    [InlineData(HttpStatusCode.BadRequest)]
    public async Task A_refused_assignment_is_a_message_the_card_can_show(HttpStatusCode status)
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Status["POST /api/v1/" + AssignPath] = status;

        var response = await panel.PostJsonAsync("/Assistant/Assign", Card());

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Contains("Could not assign the exercise. Please try again.", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Confirm_without_the_anti_forgery_token_assigns_nothing()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        var response = await panel.Browser.PostAsync("/Assistant/Assign", System.Net.Http.Json.JsonContent.Create(Card()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(panel.Api.Calls(AssignPath));
    }

    [Fact]
    public async Task A_dead_profile_session_on_confirm_answers_401()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        var response = await panel.PostJsonAsync("/Assistant/Assign", Card(), afterPage: () => panel.Api.End("profile"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ── Appointment request cards (task 7a) ────────────────────────────────

    private static readonly Guid RequestId = Guid.NewGuid();
    private static readonly Guid MayraId = Guid.NewGuid();
    private static readonly Guid BaselId = Guid.NewGuid();
    private const string RequestsGet = "GET /api/v1/admin/appointments/requests";

    private static string Accept(Guid id) => $"admin/appointments/{id}/accept";
    private static string Reject(Guid id) => $"admin/appointments/{id}/reject";

    // Twelve pending requests, soonest first: two a day from tomorrow at 10:00 and 11:00
    // clinic time (08:00 and 09:00 UTC in winter); odd ones are Mayra's.
    private static List<object> Queue(int count = 12) =>
        Enumerable.Range(1, count).Select(i => (object)new
        {
            appointmentId = i == 1 ? RequestId : Guid.NewGuid(),
            patientId = Guid.NewGuid(),
            patientName = $"Patient {i:00}",
            therapistId = i % 2 == 1 ? MayraId : BaselId,
            therapistName = i % 2 == 1 ? "Mayra Handal" : "Basel Nasser",
            scheduledAt = Helpers.ClinicTime.ToUtc(Helpers.ClinicTime.Today.AddDays(1 + (i - 1) / 2).AddHours(10 + (i - 1) % 2)),
            type = "Session",
            notes = "Please call me first",
            requestedAt = DateTime.UtcNow,
            status = "Requested",
            rescheduleFrom = (DateTime?)null
        }).ToList();

    private static List<Guid> Ids(List<object> queue) =>
        queue.Select(r => (Guid)r.GetType().GetProperty("appointmentId")!.GetValue(r)!).ToList();

    private static string Day(int fromToday) => Helpers.ClinicTime.Today.AddDays(fromToday).ToString("yyyy-MM-dd");

    [Fact]
    public async Task The_pane_has_the_request_cards_labels_and_where_they_post()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Bodies[ClinicGet] = Clinic(assistantEnabled: true);

        var html = await panel.Browser.GetStringAsync("/Patients");

        Assert.Contains("data-decide-url=\"/Assistant/Decide\"", html);
        Assert.Contains("data-more-requests-url=\"/Assistant/MoreRequests\"", html);
        Assert.Contains("data-requests-url=\"/Appointments/Requests\"", html);
        Assert.Contains("data-time-zone=\"Asia/Hebron\"", html);
        Assert.Contains("data-show-more=\"Show {0} more\"", html);
    }

    [Theory]
    [InlineData("Therapist", "accept")]
    [InlineData("Therapist", "decline")]
    [InlineData("Owner", "accept")]
    public async Task Accept_and_reject_go_through_the_same_api_calls_as_the_requests_page(string role, string decision)
    {
        using var panel = await Panel.UnlockedAsync(role);
        var path = decision == "accept" ? Accept(RequestId) : Reject(RequestId);
        panel.Api.Status["PUT /api/v1/" + path] = HttpStatusCode.NoContent;

        var response = await panel.PostJsonAsync("/Assistant/Decide", new { appointmentId = RequestId, decision });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var call = Assert.Single(panel.Api.Calls(path));
        Assert.Equal("PUT", call.Method);
        Assert.Contains($"profile|{role}", call.Token);
        Assert.Empty(panel.Api.Calls(decision == "accept" ? Reject(RequestId) : Accept(RequestId)));
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict)]   // decided by someone else meanwhile
    [InlineData(HttpStatusCode.NotFound)]   // expired, or not this therapist's patient
    public async Task A_request_no_longer_pending_says_so(HttpStatusCode status)
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Status["PUT /api/v1/" + Accept(RequestId)] = status;

        var response = await panel.PostJsonAsync("/Assistant/Decide", new { appointmentId = RequestId, decision = "accept" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("This request was already decided or is no longer pending.", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Any_other_failure_is_a_message_the_card_can_retry()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Status["PUT /api/v1/" + Reject(RequestId)] = HttpStatusCode.InternalServerError;

        var response = await panel.PostJsonAsync("/Assistant/Decide", new { appointmentId = RequestId, decision = "decline" });

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Contains("Could not update the request. Please try again.", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("Accept")]
    [InlineData(null)]
    public async Task Anything_but_accept_or_decline_never_reaches_the_api(string? decision)
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        var response = await panel.PostJsonAsync("/Assistant/Decide", new { appointmentId = RequestId, decision });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(panel.Api.Calls(Accept(RequestId)));
        Assert.Empty(panel.Api.Calls(Reject(RequestId)));
    }

    [Fact]
    public async Task Decide_without_the_anti_forgery_token_decides_nothing()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        var response = await panel.Browser.PostAsync("/Assistant/Decide",
            System.Net.Http.Json.JsonContent.Create(new { appointmentId = RequestId, decision = "accept" }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(panel.Api.Calls(Accept(RequestId)));
    }

    [Fact]
    public async Task A_dead_profile_session_on_decide_answers_401()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        var response = await panel.PostJsonAsync("/Assistant/Decide", new { appointmentId = RequestId, decision = "accept" },
            afterPage: () => panel.Api.End("profile"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ── Booking cards (task 8) ──────────────────────────────────────────────

    private const string BookPath = "admin/appointments";
    private static readonly Guid BookedPatient = Guid.NewGuid();
    private static readonly Guid SlotId = Guid.NewGuid();

    private static object Booking(string? title = "Follow-up") =>
        new { patientId = BookedPatient, slotId = SlotId, scheduledAt = "2030-01-03T08:00:00Z", title };

    [Theory]
    [InlineData("Therapist")]
    [InlineData("Owner")]
    public async Task Confirm_books_through_the_new_appointment_modals_call_with_the_cards_slot(string role)
    {
        using var panel = await Panel.UnlockedAsync(role);
        panel.Api.Status["POST /api/v1/" + BookPath] = HttpStatusCode.Created;

        var response = await panel.PostJsonAsync("/Assistant/Book", Booking());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("\"appointmentsUrl\":\"/Appointments\"", await response.Content.ReadAsStringAsync());
        var call = Assert.Single(panel.Api.Calls(BookPath), c => c.Method == "POST");
        Assert.Contains($"profile|{role}", call.Token);
        using var sent = JsonDocument.Parse(call.Body);
        Assert.Equal(BookedPatient, sent.RootElement.GetProperty("patientId").GetGuid());
        Assert.Equal(SlotId, sent.RootElement.GetProperty("slotId").GetGuid());
        Assert.Equal("Follow-up", sent.RootElement.GetProperty("title").GetString());
        Assert.Equal(new DateTime(2030, 1, 3, 8, 0, 0, DateTimeKind.Utc), sent.RootElement.GetProperty("appointmentTime").GetDateTime().ToUniversalTime());
    }

    [Fact]
    public async Task A_card_without_a_title_books_a_plain_appointment()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Status["POST /api/v1/" + BookPath] = HttpStatusCode.Created;

        await panel.PostJsonAsync("/Assistant/Book", Booking(title: "  "));

        using var sent = JsonDocument.Parse(Assert.Single(panel.Api.Calls(BookPath), c => c.Method == "POST").Body);
        Assert.Equal("Appointment", sent.RootElement.GetProperty("title").GetString());
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict)]   // the slot was taken meanwhile, or the patient is inactive
    [InlineData(HttpStatusCode.NotFound)]   // not this therapist's patient any more
    public async Task A_slot_that_cannot_be_booked_any_more_says_so(HttpStatusCode status)
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Status["POST /api/v1/" + BookPath] = status;

        var response = await panel.PostJsonAsync("/Assistant/Book", Booking());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("This time can no longer be booked. Ask Sina for another time.", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Any_other_booking_failure_is_a_message_the_card_can_retry()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Status["POST /api/v1/" + BookPath] = HttpStatusCode.InternalServerError;

        var response = await panel.PostJsonAsync("/Assistant/Book", Booking());

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Contains("Could not book the appointment. Please try again.", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_booking_without_a_slot_or_with_a_huge_title_never_reaches_the_api()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        var noSlot = await panel.PostJsonAsync("/Assistant/Book", new { patientId = BookedPatient, scheduledAt = "2030-01-03T08:00:00Z" });
        var longTitle = await panel.PostJsonAsync("/Assistant/Book", Booking(title: new string('x', 201)));

        Assert.Equal(HttpStatusCode.BadRequest, noSlot.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, longTitle.StatusCode);
        Assert.DoesNotContain(panel.Api.Calls(BookPath), c => c.Method == "POST");
    }

    [Fact]
    public async Task Book_without_the_anti_forgery_token_books_nothing()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        var response = await panel.Browser.PostAsync("/Assistant/Book", System.Net.Http.Json.JsonContent.Create(Booking()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain(panel.Api.Calls(BookPath), c => c.Method == "POST");
    }

    [Fact]
    public async Task Show_more_gives_the_next_five_not_yet_shown_without_notes()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        var queue = Queue();
        var ids = Ids(queue);
        // The first five were on the cards; two of them were decided and left the queue.
        panel.Api.Bodies[RequestsGet] = queue.Where((_, i) => i is not (0 or 3)).ToList();

        var response = await panel.PostJsonAsync("/Assistant/MoreRequests", new { shown = ids.Take(5) });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        var page = json.RootElement.GetProperty("requests").EnumerateArray().ToList();
        // Nothing unseen is skipped: requests 6 to 10, and 11 and 12 are left.
        Assert.Equal(ids.Skip(5).Take(5), page.Select(r => r.GetProperty("appointmentId").GetGuid()));
        Assert.Equal(2, json.RootElement.GetProperty("remaining").GetInt32());
        Assert.EndsWith("Z", page[0].GetProperty("scheduledAt").GetString());
        Assert.DoesNotContain("Please call me first", body);
        // The queue as this profile sees it (the page's own badge asks for it too).
        Assert.All(panel.Api.Calls("admin/appointments/requests"), c => Assert.Contains("profile|Therapist", c.Token));
    }

    [Fact]
    public async Task Show_more_keeps_the_day_and_therapists_sina_used()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        var queue = Queue();
        var ids = Ids(queue);
        panel.Api.Bodies[RequestsGet] = queue;

        // Day 2 has requests 3 and 4; Mayra's is 3.
        var response = await panel.PostJsonAsync("/Assistant/MoreRequests",
            new { shown = Array.Empty<Guid>(), day = Day(2), therapistIds = new[] { MayraId } });

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var page = json.RootElement.GetProperty("requests").EnumerateArray().ToList();
        Assert.Equal(ids[2], Assert.Single(page).GetProperty("appointmentId").GetGuid());
        Assert.Equal(0, json.RootElement.GetProperty("remaining").GetInt32());
    }

    [Fact]
    public async Task Show_more_with_a_bad_day_or_a_failed_queue_is_a_message()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        var asked = 0;
        var bad = await panel.PostJsonAsync("/Assistant/MoreRequests", new { day = "tomorrow" },
            afterPage: () => asked = panel.Api.Calls("admin/appointments/requests").Count);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal(asked, panel.Api.Calls("admin/appointments/requests").Count);

        panel.Api.Status[RequestsGet] = HttpStatusCode.InternalServerError;
        var failed = await panel.PostJsonAsync("/Assistant/MoreRequests", new { shown = Array.Empty<Guid>() });
        Assert.Equal(HttpStatusCode.BadGateway, failed.StatusCode);
        Assert.Contains("Could not load more requests. Please try again.", await failed.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_reply_with_request_cards_hands_them_to_the_script_and_decides_nothing()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Bodies[ApiKey] = new
        {
            text = "12 requests: 2 tomorrow.",
            toolsUsed = new[] { "list_appointment_requests" },
            proposals = new object[]
            {
                new
                {
                    kind = "requestQueue", total = 12, remaining = 7, day = (string?)null, therapistIds = (Guid[]?)null,
                    requests = new[] { new { appointmentId = RequestId, patientName = "Patient 01", therapistName = "Mayra Handal",
                        scheduledAt = DateTime.UtcNow.AddDays(1), rescheduleFrom = (DateTime?)null } }
                }
            }
        };

        var response = await panel.AskAssistantAsync("any requests?");

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var card = Assert.Single(json.RootElement.GetProperty("proposals").EnumerateArray().ToList());
        Assert.Equal("requestQueue", card.GetProperty("kind").GetString());
        Assert.Equal(7, card.GetProperty("remaining").GetInt32());
        Assert.Empty(panel.Api.Calls(Accept(RequestId)));
        Assert.Empty(panel.Api.Calls(Reject(RequestId)));
    }

    // ── Openings cards (task 7b) ───────────────────────────────────────────

    private static readonly Guid TherapistId = Guid.NewGuid();
    private static string SlotsPath => $"admin/therapists/{TherapistId}/slots";
    private static readonly DateTime Noon = new(2030, 1, 3, 10, 0, 0, DateTimeKind.Utc);   // Thursday 12:00 clinic time

    [Fact]
    public async Task The_pane_has_where_an_openings_card_posts()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Bodies[ClinicGet] = Clinic(assistantEnabled: true);

        var html = await panel.Browser.GetStringAsync("/Patients");

        Assert.Contains("data-openings-url=\"/Assistant/Openings\"", html);
        Assert.Contains("data-open-day=\"Open hours on {0}\"", html);
    }

    [Theory]
    [InlineData("Therapist")]
    [InlineData("Owner")]
    public async Task Confirm_opens_each_hour_through_the_schedule_pages_call(string role)
    {
        using var panel = await Panel.UnlockedAsync(role);

        var response = await panel.PostJsonAsync("/Assistant/Openings",
            new { therapistId = TherapistId, action = "open", slots = new[] { Noon.AddHours(1), Noon } });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var calls = panel.Api.Calls(SlotsPath);
        Assert.Equal(2, calls.Count);
        Assert.All(calls, c => Assert.Equal("POST", c.Method));
        Assert.All(calls, c => Assert.Contains($"profile|{role}", c.Token));
        // In order, as the grid sends them: a bare UTC wall-clock time.
        Assert.Contains("\"2030-01-03T10:00:00\"", calls[0].Body);
        Assert.Contains("\"2030-01-03T11:00:00\"", calls[1].Body);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(2, json.RootElement.GetProperty("done").GetArrayLength());
        Assert.Equal(0, json.RootElement.GetProperty("failed").GetArrayLength());
        Assert.Equal($"/Therapists/Schedule/{TherapistId}?weekStart=2029-12-31",
            json.RootElement.GetProperty("scheduleUrl").GetString());
    }

    [Fact]
    public async Task Confirm_closes_each_hour_with_the_grids_delete()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        var response = await panel.PostJsonAsync("/Assistant/Openings",
            new { therapistId = TherapistId, action = "close", slots = new[] { Noon } });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var call = Assert.Single(panel.Api.Calls(SlotsPath));
        Assert.Equal("DELETE", call.Method);
        Assert.Equal("?scheduledAt=2030-01-03T10:00:00", call.Query);
    }

    [Fact]
    public async Task Hours_the_api_refuses_come_back_as_failed()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        // A booking arrived meanwhile.
        panel.Api.Status["DELETE /api/v1/" + SlotsPath] = HttpStatusCode.Conflict;

        var response = await panel.PostJsonAsync("/Assistant/Openings",
            new { therapistId = TherapistId, action = "close", slots = new[] { Noon } });

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(0, json.RootElement.GetProperty("done").GetArrayLength());
        Assert.Equal(1, json.RootElement.GetProperty("failed").GetArrayLength());
    }

    [Theory]
    [InlineData("toggle", 0)]   // neither open nor close
    [InlineData("open", 30)]    // not on the hour
    [InlineData("open", -1)]    // no hours
    public async Task A_bad_card_never_reaches_the_api(string action, int minutes)
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        var slots = minutes < 0 ? Array.Empty<DateTime>() : [Noon.AddMinutes(minutes)];

        var response = await panel.PostJsonAsync("/Assistant/Openings", new { therapistId = TherapistId, action, slots });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Could not change the schedule. Please try again.", await response.Content.ReadAsStringAsync());
        Assert.Empty(panel.Api.Calls(SlotsPath));
    }

    [Fact]
    public async Task Openings_without_the_anti_forgery_token_change_nothing()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        var response = await panel.Browser.PostAsync("/Assistant/Openings",
            System.Net.Http.Json.JsonContent.Create(new { therapistId = TherapistId, action = "open", slots = new[] { Noon } }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(panel.Api.Calls(SlotsPath));
    }

    [Fact]
    public async Task A_dead_profile_session_on_openings_answers_401()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        var response = await panel.PostJsonAsync("/Assistant/Openings",
            new { therapistId = TherapistId, action = "open", slots = new[] { Noon } },
            afterPage: () => panel.Api.End("profile"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
