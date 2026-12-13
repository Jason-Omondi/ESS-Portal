using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;

namespace NexusEcom.Utils
{
    public class DefaultConfigs
    {
        public static readonly int STATUS_SUCCESS = 1;
        public static readonly int STATUS_ERROR = 2;
        public static readonly int STATUS_FAIL = 0;
        public static readonly string DEFAULT_DATE_FORMAT = "yyyy-MM-dd";
        public static readonly string DEFAULT_DATE_TIME_FORMAT = "yyyy-MM-dd HH:mm:ss";
        public static readonly string ERROR_MESSAGE = "An error occured while processing your request";

        // Roles recognised by the API.
        public const string ROLE_ADMIN = "Admin";
        public const string ROLE_HR = "HR";
        public const string ROLE_EMPLOYEE = "Employee";
        public static readonly string[] VALID_ROLES = { ROLE_ADMIN, ROLE_HR, ROLE_EMPLOYEE };

        // Custom JWT claim carrying the caller's employee number (used for ownership checks).
        public const string CLAIM_EMPLOYEE_NUMBER = "employee_number";

        // Rate-limiter policy applied to login/register.
        public const string AUTH_RATE_LIMIT_POLICY = "auth";

        // The built-in administrator account created on first start (password from Bootstrap:AdminPassword).
        public const string BOOTSTRAP_ADMIN_EMPLOYEE_NUMBER = "EMP000";

        private static SymmetricSecurityKey? _signingKey;
        private static string? _issuer;
        private static string? _audience;
        private static int _tokenExpiryInHours;

        // Method to initialize settings
        public static void Initialize(IConfiguration configuration)
        {
            _signingKey = GetSigningKey(configuration);
            _issuer = configuration["JwtSettings:Issuer"];
            _audience = configuration["JwtSettings:Audience"];
            _tokenExpiryInHours = int.TryParse(configuration["JwtSettings:TokenExpiryInHours"], out var h) && h > 0 ? h : 2;
        }

        /// <summary>
        /// Loads the JWT signing key from configuration (user-secrets / environment variable) and
        /// refuses missing or weak keys, so the app can never run with a guessable key.
        /// </summary>
        public static SymmetricSecurityKey GetSigningKey(IConfiguration configuration)
        {
            var secret = configuration["JwtSettings:SecretKey"];
            if (string.IsNullOrWhiteSpace(secret) || Encoding.UTF8.GetByteCount(secret) < 32)
            {
                throw new InvalidOperationException(
                    "JwtSettings:SecretKey is missing or shorter than 32 bytes. Set it with " +
                    "'dotnet user-secrets set \"JwtSettings:SecretKey\" <value> --project NexusEcom/NexusEcom.csproj' " +
                    "in Development, or the JwtSettings__SecretKey environment variable elsewhere.");
            }
            return new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));
        }

        public struct DefaultResponse
        {
            public int status { get; set; }
            public string message { get; set; }
            public bool res { get; set; }
            public string? return_value { get; set; }
            public object? data { get; set; }

            public DefaultResponse(int status, string message, string? return_value, object? data = null, bool res = false)
            {
                this.status = status;
                this.message = message;
                this.return_value = return_value;
                this.data = data;
                this.res = res;
            }
        }

        /// <summary>
        /// Issues an access token. Claims carry identity and role only - never credentials.
        /// </summary>
        public static string GenerateToken(string email, string employeeNumber, string role)
        {
            if (_signingKey == null)
                throw new InvalidOperationException("DefaultConfigs.Initialize must be called before issuing tokens.");

            var credentials = new SigningCredentials(_signingKey, SecurityAlgorithms.HmacSha256);

            var claims = new[]
            {
                new Claim(JwtRegisteredClaimNames.Sub, employeeNumber),
                new Claim(CLAIM_EMPLOYEE_NUMBER, employeeNumber),
                new Claim(ClaimTypes.Email, email ?? string.Empty),
                new Claim(ClaimTypes.Role, role),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
            };

            // notBefore doubles as the issue time that per-request revocation checks compare against.
            var now = DateTime.UtcNow;
            var token = new JwtSecurityToken(
                issuer: _issuer,
                audience: _audience,
                claims: claims,
                notBefore: now,
                expires: now.AddHours(_tokenExpiryInHours),
                signingCredentials: credentials);

            return new JwtSecurityTokenHandler().WriteToken(token);
        }

    }
}
