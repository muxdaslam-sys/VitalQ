using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using VitalQ.BusinessLogic.Interfaces;
using VitalQ.Entities.DTOs;

namespace VitalQ.API.Controllers;

/// <summary>
/// Exposes authentication endpoints: login with rate limiting, refresh token rotation, and secure sign-out.
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _authService;
    private readonly IQueueNotificationService? _notificationService;
    private readonly IWebHostEnvironment? _env;

    public AuthController(
        IAuthService authService,
        IQueueNotificationService? notificationService = null,
        IWebHostEnvironment? env = null)
    {
        _authService = authService;
        _notificationService = notificationService;
        _env = env;
    }

    #region 1. Authentication & Session Initiation

    /// <summary>
    /// User login with plain-text password (POST /api/auth/login).
    /// Rate-limited to max 10 attempts per minute per IP to defend against brute-force attacks.
    /// </summary>
    [EnableRateLimiting("LoginLimiter")]
    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        var result = await _authService.LoginAsync(request);
        if (result == null)
            return Unauthorized(new { message = "Invalid username or password" });

        if (!string.IsNullOrEmpty(result.RefreshToken))
        {
            SetCookie(result.RefreshToken);
        }

        // Notify any older open device belonging to this user so it signs out immediately
        if (_notificationService != null && !string.IsNullOrEmpty(result.AccessToken))
        {
            try
            {
                var jwt = new JwtSecurityTokenHandler().ReadJwtToken(result.AccessToken);
                var sid = jwt.Claims.FirstOrDefault(c => c.Type == "sid")?.Value;
                if (!string.IsNullOrEmpty(sid))
                {
                    await _notificationService.NotifySessionReplacedAsync(result.User.Id, sid);
                }
            }
            catch
            {
                // Non-blocking notification; backup Redis sid check still enforces single session
            }
        }

        // Keep refresh token strictly inside the HttpOnly cookie (never expose to JavaScript)
        result.RefreshToken = null;
        return Ok(result);
    }

    #endregion

    #region 2. Token Lifecycle & Rotation

    /// <summary>
    /// Exchange refresh token for a new access token (POST /api/auth/refresh).
    /// Reads token from HttpOnly cookie (optional body fallback permitted only in Development).
    /// </summary>
    [HttpPost("refresh")]
    public async Task<IActionResult> RefreshToken([FromBody] string? tokenFromBody)
    {
        var allowBodyFallback = _env?.IsDevelopment() == true;
        var refreshToken = Request.Cookies["refreshToken"] ?? (allowBodyFallback ? tokenFromBody : null);
        if (string.IsNullOrEmpty(refreshToken))
            return Unauthorized(new { message = "No refresh token provided" });

        var result = await _authService.RefreshTokenAsync(refreshToken);
        if (result == null)
            return Unauthorized(new { message = "Invalid or expired refresh token" });

        if (!string.IsNullOrEmpty(result.RefreshToken))
        {
            SetCookie(result.RefreshToken);
        }

        result.RefreshToken = null;
        return Ok(result);
    }

    #endregion

    #region 3. Session Revocation & Sign-out

    /// <summary>
    /// Logout and invalidate refresh token (POST /api/auth/logout).
    /// Supports dual revocation: via JWT Claim (if token is still active) or via HttpOnly Cookie (if JWT has expired).
    /// </summary>
    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (Guid.TryParse(userIdStr, out var userId))
        {
            // Active JWT session: revoke by claims
            await _authService.RevokeRefreshTokenAsync(userId);
        }
        else
        {
            // Edge-case fallback: If the 60-min JWT expired prior to logout,
            // revoke by the HttpOnly refresh token cookie value directly.
            var refreshToken = Request.Cookies["refreshToken"];
            if (!string.IsNullOrEmpty(refreshToken))
            {
                await _authService.RevokeByRefreshTokenAsync(refreshToken);
            }
        }

        // Cleanly purge the HttpOnly cookie with matching path and security scope
        Response.Cookies.Delete("refreshToken", new CookieOptions
        {
            HttpOnly = true,
            Secure = Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Path = "/"
        });

        return Ok(new { message = "Logged out successfully" });
    }

    #endregion

    #region 4. Secure Cookie Helpers

    private void SetCookie(string refreshToken)
    {
        // 1. HttpOnly: Inaccessible to JavaScript (protects against XSS token exfiltration).
        // 2. SameSite.Lax: Protects against CSRF while supporting same-origin SPA calls behind Nginx.
        // 3. Secure: Automatically enforced when running over TLS/HTTPS.
        Response.Cookies.Append("refreshToken", refreshToken, new CookieOptions
        {
            HttpOnly = true,
            Expires = DateTime.UtcNow.AddDays(7),
            SameSite = SameSiteMode.Lax,
            Secure = Request.IsHttps,
            Path = "/"
        });
    }

    #endregion
}
