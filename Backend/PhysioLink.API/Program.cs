using System.Text;
using Anthropic;
using FirebaseAdmin;
using Google.Apis.Auth.OAuth2;
using Microsoft.AspNetCore.Authentication.JwtBearer;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using PhysioLink.API.Authorization;
using PhysioLink.API.BackgroundServices;
using PhysioLink.API.Middleware;
using PhysioLink.API.RateLimiting;
using PhysioLink.API.Support;
using PhysioLink.Application.Assistant;
using PhysioLink.Application.ClinicalNotes.Templates;
using PhysioLink.Application.Interfaces;
using PhysioLink.Application.Profiles;
using PhysioLink.Application.Services;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Assistant;
using PhysioLink.Infrastructure.Assistant.Tools;
using PhysioLink.Infrastructure.Data;
using PhysioLink.Infrastructure.Repositories;
using FluentValidation.AspNetCore;
using PhysioLink.Infrastructure.Services;
using FluentValidation;
using PhysioLink.Application.Validators.Appointments;
using Microsoft.OpenApi.Models;



//Phase 1 build services(This is where the tools I need)
var builder = WebApplication.CreateBuilder(args);

// Fail fast on missing/weak required secrets instead of crashing later with an
// opaque NullReferenceException on the first request (or silently accepting a
// too-short signing key). Both are required in every environment.
var jwtSecret = Environment.GetEnvironmentVariable("JWT_SECRET");
if (string.IsNullOrWhiteSpace(jwtSecret) || Encoding.UTF8.GetByteCount(jwtSecret) < 32)
{
    throw new InvalidOperationException(
        "JWT_SECRET is not set or is shorter than 32 bytes. Set a strong secret (>= 32 bytes) via environment variable.");
}

var connectionString = Environment.GetEnvironmentVariable("CONNECTION_STRING");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "CONNECTION_STRING is not set. Provide the PostgreSQL connection string via environment variable.");
}

// Base64 rather than raw JSON: the service account's private_key field has embedded
// newlines, which get mangled pasting multi-line JSON into a single Railway env var.
var firebaseCredentialsB64 = Environment.GetEnvironmentVariable("FIREBASE_SERVICE_ACCOUNT_JSON_B64");
if (!string.IsNullOrWhiteSpace(firebaseCredentialsB64))
{
    var firebaseCredentialsJson = Encoding.UTF8.GetString(Convert.FromBase64String(firebaseCredentialsB64));

    // One-time for the process: FirebaseMessaging.DefaultInstance reads off the
    // FirebaseApp created here, and creating a second one with the same name throws.
    // If integration tests ever spin up WebApplicationFactory more than once per
    // process, this line is what breaks — guard it there, not here.
    FirebaseApp.Create(new AppOptions
    {
        Credential = GoogleCredential.FromJson(firebaseCredentialsJson)
    });
}
else if (builder.Environment.IsProduction())
{
    // Required in production (Railway). Fail fast rather than discovering a
    // broken FirebaseMessaging.DefaultInstance on the first push send.
    throw new InvalidOperationException(
        "FIREBASE_SERVICE_ACCOUNT_JSON_B64 is not set. Base64-encode the Firebase service account JSON (Firebase console -> Project settings -> Service accounts -> Generate new private key) and provide it via environment variable.");
}
else
{
    // Local dev without Firebase creds: skip init. Push sends become no-ops that
    // the assignment/appointment services already swallow, so the rest of the API
    // still works.
    Console.WriteLine("[warn] FIREBASE_SERVICE_ACCOUNT_JSON_B64 not set — push notifications disabled for this run.");
}

// Add services to the container.
//add swagger services
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.ApiKey,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
    });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });
});

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(
            new System.Text.Json.Serialization.JsonStringEnumConverter());
    });
builder.Services.AddFluentValidationAutoValidation();
builder.Services.AddApiAuthorization();
// Shared secret that lets the trusted first-party admin panel bypass IP rate limiting.
// Dev falls back to a well-known value so both apps match out of the box; production
// MUST set INTERNAL_API_KEY (same value on the API and the admin panel).
var internalApiKey = Environment.GetEnvironmentVariable("INTERNAL_API_KEY")
    ?? (builder.Environment.IsDevelopment() ? "dev-internal-key" : null);
builder.Services.AddApiRateLimiting(internalApiKey);
// Opens the PhysioLink support endpoints; they answer 404 while it isn't set.
builder.Services.AddSingleton(new SupportKey(Environment.GetEnvironmentVariable(SupportKey.EnvironmentVariable)));
builder.Services.AddMemoryCache();



builder.Services.AddDbContext<PhysioLinkDbContext>(options =>
    options.UseNpgsql(connectionString));



builder.Services.AddValidatorsFromAssemblyContaining<AppointmentValidator>();

builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails(); //this line is required because it tells ASP.Net Core to use the ProblemDetails
                                      //format throughout the pipeline, not only in the handler.
builder.Services.AddHttpContextAccessor();

builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddScoped<ITokenService, TokenService>();
builder.Services.AddScoped<IPasswordHasher<ApplicationUser>, PasswordHasher<ApplicationUser>>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IAuthSessionService, AuthSessionService>();
builder.Services.AddScoped<IProfileAccessService, ProfileAccessService>();
builder.Services.AddScoped<IProfileManagementService, ProfileManagementService>();
builder.Services.AddSingleton<ISecretHasher, SecretHasher>();
builder.Services.AddScoped<IExerciseRepository,ExerciseRepository>();
builder.Services.AddScoped<IExerciseService, ExerciseService>();
builder.Services.AddScoped<IAppointmentRepository,AppointmentRepository>();
builder.Services.AddScoped<IAppointmentService, AppointmentService>();
builder.Services.AddScoped<IPatientRepository,PatientRepository>();
builder.Services.AddScoped<IPatientService, PatientService>();
builder.Services.AddScoped<ICurrentClinicService, CurrentClinicService>();
builder.Services.AddScoped<IAdminTherapistService, AdminTherapistService>();
builder.Services.AddScoped<IAdminPatientService, AdminPatientService>();
builder.Services.AddScoped<IPatientAttachmentService, PatientAttachmentService>();
builder.Services.AddScoped<IPatientProgressService, PatientProgressService>();
builder.Services.AddScoped<IAdminAssignmentService, AdminAssignmentService>();
builder.Services.AddScoped<ITherapistReminderService, TherapistReminderService>();
builder.Services.AddScoped<IAdminAppointmentService, AdminAppointmentService>();
builder.Services.AddScoped<IAdminSlotService, AdminSlotService>();
builder.Services.AddScoped<ISlotExpiryService, SlotExpiryService>();
builder.Services.AddScoped<IPatientSlotService, PatientSlotService>();
builder.Services.AddScoped<IAdminExerciseService, AdminExerciseService>();
builder.Services.AddScoped<IAdminDashboardService, AdminDashboardService>();
builder.Services.AddScoped<IClinicSettingsService, ClinicSettingsService>();
builder.Services.AddScoped<IProfilePhotoService, ProfilePhotoService>();
builder.Services.AddScoped<ISupportService, SupportService>();
builder.Services.Configure<AssistantOptions>(builder.Configuration.GetSection(AssistantOptions.Section));
// Without the key the API still runs; only Sina fails, and the panel just says "Something
// went wrong". Say so at startup.
if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")))
    Console.WriteLine("[warn] ANTHROPIC_API_KEY not set — Sina (the assistant) will fail for this run.");
builder.Services.AddSingleton(new AnthropicClient());           // reads ANTHROPIC_API_KEY
// The loop gets the metered client, which adds each call's tokens to the clinic's usage;
// the model behind it is the keyed one.
builder.Services.AddKeyedSingleton<ILlmClient, AnthropicLlmClient>(MeteredLlmClient.ModelKey);
builder.Services.AddScoped<ILlmClient>(sp => new MeteredLlmClient(
    sp.GetRequiredKeyedService<ILlmClient>(MeteredLlmClient.ModelKey),
    sp.GetRequiredService<IAssistantUsage>(),
    sp.GetRequiredService<ILogger<MeteredLlmClient>>()));
// Sina's voice: Speechify with its key, otherwise Azure with its two. Optional: without any
// of them the panel uses the browser's own voice.
var speechifyKey = new SpeechifyKey(Environment.GetEnvironmentVariable("SPEECHIFY_API_KEY"));
builder.Services.AddSingleton(speechifyKey);
builder.Services.AddSingleton(new AzureSpeechKey(
    Environment.GetEnvironmentVariable("AZURE_SPEECH_KEY"), Environment.GetEnvironmentVariable("AZURE_SPEECH_REGION")));
if (string.IsNullOrWhiteSpace(speechifyKey.Key))
    builder.Services.AddHttpClient<ISpeechClient, AzureSpeechClient>(http => http.Timeout = TimeSpan.FromSeconds(10));
else
    builder.Services.AddHttpClient<ISpeechClient, SpeechifySpeechClient>(http => http.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<IAssistantUsage, AssistantUsageService>();
builder.Services.AddScoped<IAssistantTool, GetAppointmentsTool>();
builder.Services.AddScoped<IAssistantTool, SearchPatientsTool>();
builder.Services.AddScoped<IAssistantTool, GetPatientProgressTool>();
builder.Services.AddScoped<IAssistantTool, ListAppointmentRequestsTool>();
builder.Services.AddScoped<IAssistantTool, GetClinicOverviewTool>();
builder.Services.AddScoped<IAssistantTool, SearchExercisesTool>();
builder.Services.AddScoped<IAssistantTool, ProposeAssignmentTool>();
builder.Services.AddScoped<IAssistantTool, ProposeRequestDecisionTool>();
builder.Services.AddScoped<IAssistantTool, ProposeOpeningsTool>();
builder.Services.AddScoped<IAssistantTool, ProposeCloseOpeningsTool>();
builder.Services.AddScoped<IAssistantTool, ProposeAppointmentTool>();
// One per request: the cards the tools prepare travel back with the reply.
builder.Services.AddScoped<AssistantProposals>();
builder.Services.AddScoped<AssistantService>();
builder.Services.AddSingleton<IPushNotificationSender, FirebasePushNotificationSender>();

// Clinical note templates are defined in code. Built here (not lazily) so a broken
// template definition stops the API at startup instead of on a therapist's first save.
builder.Services.AddSingleton<IClinicalNoteTemplateRegistry>(ClinicalNoteTemplateRegistry.CreateDefault());
builder.Services.AddScoped<IClinicalNoteService, ClinicalNoteService>();
builder.Services.AddScoped<ITemplateFeedbackService, TemplateFeedbackService>();

// Daily exercise reminders: a once-a-minute timer that runs one dispatcher pass
// per tick in its own scope.
builder.Services.AddScoped<IReminderDispatcher, ReminderDispatcher>();
builder.Services.AddHostedService<ExerciseReminderBackgroundService>();


builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = "physiolink-api",
            ValidAudience = "physiolink-flutter",
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(jwtSecret))
        };
        // .NET accepts a token for 5 minutes after it expires. A profile's lasts 15
        // minutes and means it: that is how soon a reset PIN or a removed therapist is
        // out. Patients' tokens keep the 5 minutes, as before.
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = context =>
            {
                if (context.Principal!.HasClaim(c => c.Type == AuthClaims.ProfileId)
                    && context.SecurityToken.ValidTo < DateTime.UtcNow)
                {
                    context.Fail("The profile token has expired.");
                }
                return Task.CompletedTask;
            }
        };
    });

//Phase 2 configure http request pipelines(this is what happens when a request comes in)
var app = builder.Build();

if (app.Services.GetRequiredService<SupportKey>().IsTooShort)
{
    app.Logger.LogWarning("{Variable} is shorter than {MinLength} characters, so the support endpoints are off.",
        SupportKey.EnvironmentVariable, SupportKey.MinLength);
}

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<PhysioLinkDbContext>();
    await db.Database.MigrateAsync();
}

// Demo/seed data (known-password admin + patient accounts) must never run in
// production — it would create real, loginable accounts with public passwords,
// and the per-email patient blocks would seed even into a populated prod database.
if (app.Environment.IsDevelopment())
{
    await DbSeeder.SeedAsync(app.Services);
}



if (app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
    // Configure the HTTP request pipeline.
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseExceptionHandler();

// Security response headers on every response (JSON API + the static privacy/support
// pages). nosniff pins declared content types; DENY/frame-ancestors block clickjacking;
// the CSP allows the inline styles those static pages use but nothing cross-origin.
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["X-Content-Type-Options"] = "nosniff";
    headers["X-Frame-Options"] = "DENY";
    headers["Referrer-Policy"] = "no-referrer";
    headers["Content-Security-Policy"] =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data:; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
    await next();
});

// Serve wwwroot/ (e.g. /images/*.mov demo videos) so the mobile app can stream
// exercise videos over the network. Placed before auth so files stay public.
app.UseStaticFiles();

app.UseAuthentication();
app.UseAuthorization();
app.UseTemporarySecretGate();

// Rate limiting sits after auth so limiter partitions could later key off the
// authenticated user, and before endpoints so throttled requests never reach them.
app.UseRateLimiter();

app.MapGet("/health", () => Results.Ok("healthy")).AllowAnonymous();

app.MapControllers();
app.Run();

// Lets the tests start the API (WebApplicationFactory<Program>).
public partial class Program { }

