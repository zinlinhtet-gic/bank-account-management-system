using System.Windows.Threading;
using bams.desktop.Commands;
using bams.desktop.Constants;
using bams.desktop.DTOs.Auth;
using bams.desktop.Exceptions;
using bams.desktop.Services;
using bams.desktop.Utils;

namespace bams.desktop.ViewModels;

/// <summary>
/// ViewModel for the login screen.
/// </summary>
public sealed class LoginViewModel : ViewModelBase
{
    private readonly IAuthenticationService _authenticationService;
    private readonly AuthContext _authContext;
    private readonly ILoginLockStore _loginLockStore;
    private string _username = string.Empty;
    private string _password = string.Empty;
    private bool _isBusy;
    private string _errorMessage = string.Empty;
    private string _statusMessage = string.Empty;
    private bool _requiresPasswordChange;
    private bool _isLoginLocked;
    private DateTime _lockEndsAtUtc;
    private DispatcherTimer? _lockTimer;

    // How often the lock countdown text refreshes.
    private static readonly TimeSpan LoginLockCheckInterval = TimeSpan.FromSeconds(1);

    public LoginViewModel(
        IAuthenticationService authenticationService,
        AuthContext authContext,
        ILoginLockStore loginLockStore)
    {
        _authenticationService = authenticationService;
        _authContext = authContext;
        _loginLockStore = loginLockStore;

        // Explains why the user is back here, e.g. "Your session has expired. Please log in again."
        if (!string.IsNullOrEmpty(_authContext.SignInNotice))
        {
            _errorMessage = _authContext.SignInNotice;
            _authContext.SignInNotice = null;
        }

        LoginCommand = new RelayCommand(
            async _ => await LoginAsync(CancellationToken.None),
            _ => CanLogin());
    }

    public string Username
    {
        get => _username;
        set
        {
            if (SetProperty(ref _username, value))
            {
                ApplyRememberedLockForUsername();
                LoginCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string Password
    {
        get => _password;
        set
        {
            if (SetProperty(ref _password, value))
            {
                LoginCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsNotBusy));
                LoginCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsNotBusy => !IsBusy;

    public string ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public string StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (SetProperty(ref _statusMessage, value))
            {
                OnPropertyChanged(nameof(HasStatus));
            }
        }
    }

    public bool HasStatus => !string.IsNullOrEmpty(StatusMessage);

    public bool RequiresPasswordChange
    {
        get => _requiresPasswordChange;
        private set
        {
            if (SetProperty(ref _requiresPasswordChange, value))
            {
                OnPropertyChanged(nameof(DoesNotRequirePasswordChange));
            }
        }
    }

    public bool DoesNotRequirePasswordChange => !RequiresPasswordChange;

    public RelayCommand LoginCommand { get; }

    private bool CanLogin()
    {
        return !IsBusy && !IsLoginLocked;
    }

    /// <summary>True while the server has locked login after too many failed attempts.</summary>
    public bool IsLoginLocked
    {
        get => _isLoginLocked;
        private set
        {
            if (SetProperty(ref _isLoginLocked, value))
            {
                LoginCommand.RaiseCanExecuteChanged();
            }
        }
    }

    // Disables the sign-in button until the server-reported lock expires, then re-enables it.
    // The server enforces the lock; this only mirrors it so the user is not left retrying.
    private void StartLoginLockCountdown(DateTime lockEndsAtUtc)
    {
        _lockTimer?.Stop();
        _lockEndsAtUtc = lockEndsAtUtc;
        IsLoginLocked = true;

        _lockTimer = new DispatcherTimer { Interval = LoginLockCheckInterval };
        _lockTimer.Tick += (_, _) => UpdateLoginLockCountdown();
        _lockTimer.Start();
        UpdateLoginLockCountdown();
    }

    // Shows the remaining lock time; unlocks the button and clears the message once the lock has expired.
    private void UpdateLoginLockCountdown()
    {
        var remaining = _lockEndsAtUtc - DateTime.UtcNow;

        if (remaining > TimeSpan.Zero)
        {
            ErrorMessage = $"{MessageCatalog.GetMessage(MessageCode.LoginTemporarilyLocked)} ({remaining:mm\\:ss} remaining)";
            return;
        }

        StopLoginLockCountdown();
        _loginLockStore.ClearLock(Username);
    }

    // Stops the countdown, re-enables sign-in and removes the lock message.
    private void StopLoginLockCountdown()
    {
        _lockTimer?.Stop();
        _lockTimer = null;

        if (IsLoginLocked)
        {
            IsLoginLocked = false;
            ErrorMessage = string.Empty;
        }
    }

    // Locks or unlocks the button for the username now typed, using the lock remembered from earlier attempts
    // (including before an app restart). Locks are per username, matching the server.
    private void ApplyRememberedLockForUsername()
    {
        var lockEndsAtUtc = _loginLockStore.GetLockEndUtc(Username);

        if (lockEndsAtUtc is { } endsAtUtc && endsAtUtc > DateTime.UtcNow)
        {
            StartLoginLockCountdown(endsAtUtc);
        }
        else
        {
            StopLoginLockCountdown();
        }
    }

    // Picks the lock length from the server's Retry-After value, falling back to the default lock duration.
    private static TimeSpan GetLockDuration(ApiException exception)
    {
        return exception.RetryAfterSeconds is > 0 and var seconds
            ? TimeSpan.FromSeconds(seconds)
            : PresenceConstants.DefaultLoginLockDuration;
    }

    // Authenticates the user through the service layer and sets up the auth context. The next screen is opened only
    // after the login attempt has fully finished, so a failure while building that screen is not reported as a
    // failed login (and is left to the application's unhandled-exception handling).
    private async Task LoginAsync(CancellationToken cancellationToken)
    {
        if (IsBusy)
        {
            return;
        }

        // Set once the server accepted the credentials; a later failure must undo the half-signed-in state.
        var isTokenSet = false;
        Action? openNextScreen = null;

        try
        {
            IsBusy = true;
            ErrorMessage = string.Empty;
            StatusMessage = string.Empty;

            // Validate input
            if (string.IsNullOrWhiteSpace(Username))
            {
                ErrorMessage = "Please enter your username.";
                return;
            }

            if (string.IsNullOrWhiteSpace(Password))
            {
                ErrorMessage = "Please enter your password.";
                return;
            }

            var request = new LoginRequest(Username, Password);
            var response = await _authenticationService.LoginAsync(request, cancellationToken);

            // Set auth token for subsequent requests
            _authenticationService.SetAuthToken(response.Token);
            isTokenSet = true;
            _loginLockStore.ClearLock(Username);

            // Check if password change is required
            RequiresPasswordChange = response.RequiresPasswordChange;

            if (RequiresPasswordChange)
            {
                // Preserve the authenticated identity while the password change screen is shown.
                // Permissions are loaded after the password is changed.
                _authContext.SetSession(
                    response.Username,
                    response.FullName,
                    response.Role,
                    new List<string>(),
                    response.Token,
                    response.Expiration);

                AppLog.WriteInformation("Login succeeded; password change is required before continuing.");
                StatusMessage = "You must change your password before continuing.";
                openNextScreen = OnPasswordChangeRequired;
            }
            else
            {
                // Fetch user permissions
                var permissionsResponse = await _authenticationService.GetPermissionsAsync(cancellationToken);

                // Set up the auth context with user session
                _authContext.SetSession(
                    response.Username,
                    response.FullName,
                    response.Role,
                    permissionsResponse.Permissions.ToList(),
                    response.Token,
                    response.Expiration);
                _authContext.UserId = permissionsResponse.UserId;

                AppLog.WriteInformation("Login succeeded and user permissions were loaded.");
                StatusMessage = $"Welcome, {response.FullName}! Logged in as {response.Role}";

                // Navigate to main application once the attempt has finished (below).
                openNextScreen = OnLoginSuccess;
            }
        }
        catch (AppException exception)
        {
            // Server and network failures already carry a user-facing message for their MessageCode
            // (e.g. InvalidCredentials, UserAccountDisabled, NetworkUnavailable).
            AppLog.WriteError("Login failed because of an application or service error.", exception);
            ClearSignedInStateIfSet(isTokenSet);
            ErrorMessage = exception.Message;

            // The server locked login after repeated failures: block further attempts until it expires.
            if (exception is ApiException { Code: MessageCode.LoginTemporarilyLocked } lockedException)
            {
                var lockEndsAtUtc = DateTime.UtcNow + GetLockDuration(lockedException);
                _loginLockStore.SaveLock(Username, lockEndsAtUtc);
                StartLoginLockCountdown(lockEndsAtUtc);
            }
        }
        catch (Exception exception)
        {
            LogError("Login failed unexpectedly.", exception);
            ClearSignedInStateIfSet(isTokenSet);
            ErrorMessage = MessageCatalog.GetMessage(MessageCode.ClientError);
        }
        finally
        {
            IsBusy = false;
        }

        openNextScreen?.Invoke();
    }

    // A step after the token was accepted failed (e.g. loading permissions), so the user is not signed in:
    // drop the bearer token and any session state so no later request runs as this user.
    private void ClearSignedInStateIfSet(bool isTokenSet)
    {
        if (!isTokenSet)
        {
            return;
        }

        _authenticationService.ClearAuthToken();
        _authContext.ClearSession();
    }

    // Event raised when login is successful for navigation purposes
    public event Action? OnLoginSuccess;

    // Event raised when password change is required
    public event Action? OnPasswordChangeRequired;
}
