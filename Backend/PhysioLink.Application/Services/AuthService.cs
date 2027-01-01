using Microsoft.AspNetCore.Identity;
using PhysioLink.Application.DTOs.Auth;
using PhysioLink.Application.Interfaces;

using PhysioLink.Domain.Entities;

namespace PhysioLink.Application.Services
{
    public class AuthService : IAuthService
    {
        // The minimum length a patient may set. Matches the app's own client-side rule,
        // so the two never disagree; enforced here so the API can't be bypassed directly.
        public const int MinPasswordLength = 6;

        // Patient-login brute-force protection. The shared clinic-admin login is deliberately
        // NOT locked (all staff know it — one person could otherwise lock a whole clinic out).
        private const int MaxFailedPatientLogins = 5;
        private static readonly TimeSpan PatientLockoutDuration = TimeSpan.FromMinutes(15);

        private readonly IPasswordHasher<ApplicationUser> _passwordHasher;
        private readonly ITokenService _tokenService;
        private readonly IUserRepository _userRepository;
        private readonly IPatientRepository _patientRepository;
        private readonly IAuthSessionService _sessions;

        // A throwaway hash we verify against when the account doesn't exist, so a missing
        // username/email costs the same PBKDF2 work as a real one — no timing oracle that
        // reveals which accounts exist.
        private readonly ApplicationUser _timingDummyUser;
        private readonly string _timingDummyHash;

        public AuthService(IPasswordHasher<ApplicationUser> passwordHasher, ITokenService tokenService, IUserRepository userRepository, IPatientRepository patientRepository, IAuthSessionService sessions)
        {
            _passwordHasher = passwordHasher;
            _tokenService = tokenService;
            _userRepository = userRepository;
            _patientRepository = patientRepository;
            _sessions = sessions;

            _timingDummyUser = new ApplicationUser("n", "a", null, string.Empty, UserRoles.Patient, Guid.Empty);
            _timingDummyHash = passwordHasher.HashPassword(_timingDummyUser, "timing-equalizer-not-a-real-password");
        }


        public async Task<AuthResponseDto?> LoginAsync(LoginRequestDto loginRequest)
        {
            var userPassword = loginRequest.Password;

            ApplicationUser? user = null;
            if (!string.IsNullOrWhiteSpace(loginRequest.Username))
            {
                user = await _userRepository.GetUserByUsernameAsync(loginRequest.Username);
            }
            else if (!string.IsNullOrWhiteSpace(loginRequest.Email))
            {
                user = await _userRepository.GetUserByEmailAsync(loginRequest.Email);
            }

            if(user == null)
            {
                // Equalise timing with the found-account path so a 401 can't be used to
                // tell which usernames/emails are registered.
                _passwordHasher.VerifyHashedPassword(_timingDummyUser, _timingDummyHash, userPassword ?? string.Empty);
                return null;
            }

            // Patient accounts lock for a while after too many wrong passwords. Checked before
            // verifying, so a locked account can't be hammered. Clinic-admin is never locked.
            var isPatient = user.Role == UserRoles.Patient;
            if (isPatient && user.LockoutEnd is { } until && until > DateTime.UtcNow)
            {
                return null;
            }

            var result = _passwordHasher.VerifyHashedPassword(user,  user.PasswordHash, userPassword);
            if (result == PasswordVerificationResult.Failed)
            {
                if (isPatient)
                {
                    await RegisterFailedPatientLoginAsync(user);
                }
                return null;
            }

            // A good password clears any earlier failures (persisted by the token issue below).
            if (isPatient && (user.FailedLoginCount != 0 || user.LockoutEnd != null))
            {
                user.FailedLoginCount = 0;
                user.LockoutEnd = null;
            }

            if (user.Role == UserRoles.ClinicAdmin)
            {
                return await StartClinicSessionAsync(user);
            }

            // LoginAsync � after password verification passes:
            var (accessToken, refreshToken) = await IssueTokensAsync(user);

            var patient = await _patientRepository.GetPatientByUserIdAsync(user.ApplicationUserId);
            var clinicName = await _userRepository.GetClinicNameAsync(user.ClinicId);

            return new AuthResponseDto
            {
                AccessToken = accessToken,
                RefreshToken = refreshToken,
                PatientId = patient?.PatientId ?? Guid.Empty,
                ClinicName = clinicName,
                Role = user.Role,
                MustChangePassword = user.MustChangePassword
            };

        }

        // One more wrong password for a patient; at the threshold the account is locked for
        // PatientLockoutDuration and the counter resets so the next window starts clean.
        private async Task RegisterFailedPatientLoginAsync(ApplicationUser user)
        {
            user.FailedLoginCount += 1;
            if (user.FailedLoginCount >= MaxFailedPatientLogins)
            {
                user.LockoutEnd = DateTime.UtcNow.Add(PatientLockoutDuration);
                user.FailedLoginCount = 0;
            }
            await _userRepository.UpdateAsync(user);
        }

        public async Task<bool> LogoutAsync(string token)
        {
            

            ApplicationUser? user = await _userRepository.GetUserByTokenAsync(token);
            if(user != null){
            user.RefreshToken = null;
            user.RefreshTokenExpiry = null;

            await _userRepository.UpdateAsync(user);

            // Stop pushing to this phone once the patient signs out of it — the next
            // person to use the device must not receive this patient's notifications.
            await _patientRepository.ClearDeviceTokenAsync(user.ApplicationUserId);
            return true;
            }

            var session = await _sessions.FindClinicSessionAsync(token);
            if (session == null)
            {
                return false;
            }

            await _sessions.EndAsync(session);
            return true;
        }

        public async Task<AuthResponseDto?> RefreshAsync(string token)
        {
            var user = await _userRepository.GetUserByTokenAsync(token);
            if(user == null) {return await RefreshClinicSessionAsync(token);}

            // A clinic login from before sessions were per device: sign in again.
            if (user.Role == UserRoles.ClinicAdmin) {return null;}
            
            if (user.RefreshTokenExpiry < DateTime.UtcNow)
            {
               return null;
            }

            // RefreshAsync � same:
            var (accessToken, refreshToken) = await IssueTokensAsync(user);

            var patient = await _patientRepository.GetPatientByUserIdAsync(user.ApplicationUserId);

            return new AuthResponseDto
            {
                AccessToken = accessToken,
                RefreshToken = refreshToken,
                PatientId = patient?.PatientId ?? Guid.Empty,
                MustChangePassword = user.MustChangePassword
            };
        }

        public async Task<AuthResponseDto?> ChangePasswordAsync(Guid userId, string? currentPassword, string newPassword)
        {
            if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < MinPasswordLength)
            {
                return null;
            }

            var user = await _userRepository.GetUserByIdAsync(userId);
            if (user == null)
            {
                return null;
            }

            // First-time forced change: the patient already proved they hold the
            // temporary password by logging in with it, so we don't ask for it again.
            // A voluntary change (must-change flag already cleared) still requires the
            // current password to be supplied and verified.
            if (!user.MustChangePassword)
            {
                if (string.IsNullOrWhiteSpace(currentPassword))
                {
                    return null;
                }

                var result = _passwordHasher.VerifyHashedPassword(user, user.PasswordHash, currentPassword);
                if (result == PasswordVerificationResult.Failed)
                {
                    return null;
                }
            }

            user.PasswordHash = _passwordHasher.HashPassword(user, newPassword);
            user.MustChangePassword = false;

            // Rotate tokens so the caller ends up with a fresh session that reflects
            // the cleared must-change flag, rather than reusing the temporary-password one.
            // IssueTokensAsync's single UpdateAsync persists the password change too.
            var (accessToken, refreshToken) = await IssueTokensAsync(user);

            var patient = await _patientRepository.GetPatientByUserIdAsync(user.ApplicationUserId);
            var clinicName = await _userRepository.GetClinicNameAsync(user.ClinicId);

            return new AuthResponseDto
            {
                AccessToken = accessToken,
                RefreshToken = refreshToken,
                PatientId = patient?.PatientId ?? Guid.Empty,
                ClinicName = clinicName,
                MustChangePassword = false
            };
        }

        public async Task<AuthResponseDto?> ChangePasswordWithCurrentAsync(Guid userId, string currentPassword, string newPassword, string? deviceRefreshToken = null)
        {
            if (string.IsNullOrWhiteSpace(currentPassword) || string.IsNullOrWhiteSpace(newPassword)
                || newPassword.Length < MinPasswordLength)
            {
                return null;
            }

            var user = await _userRepository.GetUserByIdAsync(userId);
            if (user == null)
            {
                return null;
            }

            var result = _passwordHasher.VerifyHashedPassword(user, user.PasswordHash, currentPassword);
            if (result == PasswordVerificationResult.Failed)
            {
                return null;
            }

            user.PasswordHash = _passwordHasher.HashPassword(user, newPassword);
            user.MustChangePassword = false;

            // In this order, so nobody can sign back in with the old password in between.
            await _userRepository.UpdateAsync(user);
            // Open profiles too, or a lost tablet with one open would go on working. Only the
            // profile open on the device doing this stays.
            var here = string.IsNullOrEmpty(deviceRefreshToken)
                ? null
                : await _sessions.FindProfileSessionAsync(deviceRefreshToken);
            await _sessions.EndAllAsync(user.ApplicationUserId,
                here?.ApplicationUserId == user.ApplicationUserId ? here.AuthSessionId : null);
            return await StartClinicSessionAsync(user);
        }

        private async Task<AuthResponseDto> StartClinicSessionAsync(ApplicationUser user)
        {
            return new AuthResponseDto
            {
                AccessToken = _tokenService.GenerateClinicSessionToken(user),
                RefreshToken = await _sessions.StartClinicSessionAsync(user.ApplicationUserId),
                ClinicName = await _userRepository.GetClinicNameAsync(user.ClinicId),
                // The panel admits this account by its role, though the token has none.
                Role = user.Role,
                MustChangePassword = user.MustChangePassword
            };
        }

        private async Task<AuthResponseDto?> RefreshClinicSessionAsync(string token)
        {
            var session = await _sessions.FindClinicSessionAsync(token);
            if (session == null)
            {
                return null;
            }

            var user = await _userRepository.GetUserByIdAsync(session.ApplicationUserId);
            if (user == null)
            {
                return null;
            }

            var refreshToken = await _sessions.RotateAsync(session, token);
            if (refreshToken == null)
            {
                return null;
            }

            return new AuthResponseDto
            {
                AccessToken = _tokenService.GenerateClinicSessionToken(user),
                RefreshToken = refreshToken,
                MustChangePassword = user.MustChangePassword
            };
        }

        // Patients only: issues a fresh access token and rotates the refresh token onto the user
        // (7-day sliding expiry), persisting the change with a single UpdateAsync.
        // Any other pending edits already made to `user` are saved in the same call.
        private async Task<(string AccessToken, string RefreshToken)> IssueTokensAsync(ApplicationUser user)
        {
            var accessToken = _tokenService.GenerateAccessToken(user);
            var refreshToken = _tokenService.GenerateRefreshToken();

            user.RefreshToken = refreshToken;
            user.RefreshTokenExpiry = DateTime.UtcNow.AddDays(7);

            await _userRepository.UpdateAsync(user);
            return (accessToken, refreshToken);
        }
    }
}