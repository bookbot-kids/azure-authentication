using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Authentication.Shared.Library;
using Authentication.Shared.Services;
using Extensions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace Authentication
{
    /// <summary>
    /// Subscribe new user to sendy list
    /// </summary>
    public class SubscribeNewUser : BaseFunction
    {
        /// <summary>
        /// How long after an account is made it still counts as new. Names are asked for after the first sign-in, so
        /// this leaves days for someone who stopped half way.
        /// </summary>
        static readonly TimeSpan NewAccountAge = TimeSpan.FromDays(7);

        /// <summary>An account with no known age counts as new: a repeated welcome is better than a missing one.</summary>
        public static bool IsNewAccount(DateTime? created, DateTime now) =>
            created == null || created == default(DateTime) || now - created.Value.ToUniversalTime() < NewAccountAge;

        [Function("SubscribeNewUser")]
        public Task<IActionResult> RunFunction(
            [HttpTrigger(AuthorizationLevel.Function, "get", "post", Route = null)] HttpRequest req,
            FunctionContext executionContext) =>
            Run(req, executionContext.GetLogger<SubscribeNewUser>());

        public async Task<IActionResult> Run(HttpRequest req, ILogger log)
        {
            // Set the logger instance
            Logger.Log = log;
            var ipAddress = HttpHelper.GetIpFromRequestHeaders(req);
            string country = req.Query["country"];
            string email = req.Query["email"];
            email = email?.NormalizeEmail();
            string firstName = req.Query["first_name"];
            string lastName = req.Query["last_name"];
            string language = req.Query["language"];
            string os = req.Query["os"];
            string appId = req.Query["app_id"];
            string userType = req.Query["user_type"];
            var name = string.IsNullOrWhiteSpace(firstName) ?
                      (string.IsNullOrWhiteSpace(lastName) ? "" : lastName) :
                      (string.IsNullOrWhiteSpace(lastName) ? firstName : $"{firstName} {lastName}");
            string gclid = req.Query["gclid"];
            string fbc = req.Query["fbc"];
            if (string.IsNullOrWhiteSpace(name))
            {
                return CreateErrorResponse("Must provide first_name or last_name");
            }

            if(string.IsNullOrWhiteSpace(email))
            {
                return CreateErrorResponse("email is invalid");
            }

            var user = await AWSService.Instance.FindUserByEmail(email);
            if(user == null)
            {
                return CreateErrorResponse($"User $email is invalid");
            }           

            string qrcodeUrl = null;
            try
            {
                if (IsNewAccount(user.UserCreateDate, DateTime.UtcNow))
                {
                    qrcodeUrl = await AnalyticsService.Instance.SubscribeNewUser(email, name, ipAddress, appId, language: language, country: country, os: os, userType: userType);
                }
                else
                {
                    // The app calls this whenever it takes a sign-in for a new account. It is sometimes wrong, and a
                    // teacher of two years must not get the welcome offer from each classroom tablet.
                    log.LogInformation("SubscribeNewUser skipped the welcome steps for an existing account");
                }
            }
            catch (System.Exception ex)
            {
                // a welcome step (offer link, QR code, mailing lists) must not stop the user's profile update below
                log.LogError($"{AnalyticsService.WelcomeFlowFailed}: new user {email} (subscribe, app {appId}) signed up without the welcome offer: {ex.Message} ({ex.InnerException?.Message})");
            }

            // update user info
            var updateParams = new Dictionary<string, string>();
            if (!string.IsNullOrWhiteSpace(country) && AWSService.Instance.GetUserAttributeValue(user, "custom:country") != country)
            {
                updateParams["custom:country"] = country;
            }

            if (!string.IsNullOrWhiteSpace(ipAddress) && AWSService.Instance.GetUserAttributeValue(user, "custom:ipAddress") != ipAddress)
            {
                updateParams["custom:ipAddress"] = ipAddress;
            }

            if (!string.IsNullOrWhiteSpace(language) && AWSService.Instance.GetUserAttributeValue(user, "custom:language") != language)
            {
                updateParams["custom:language"] = language;
            }

            if (!string.IsNullOrWhiteSpace(os) && AWSService.Instance.GetUserAttributeValue(user, "custom:os") != os)
            {
                updateParams["custom:os"] = os;
            }

            if (!string.IsNullOrWhiteSpace(qrcodeUrl) && AWSService.Instance.GetUserAttributeValue(user, "custom:qrcode") != qrcodeUrl)
            {
                updateParams["custom:qrcode"] = qrcodeUrl;
            }

            if (!string.IsNullOrWhiteSpace(userType) && AWSService.Instance.GetUserAttributeValue(user, "custom:type") != userType)
            {
                updateParams["custom:type"] = userType;
            }

            if (!string.IsNullOrWhiteSpace(appId) && AWSService.Instance.GetUserAttributeValue(user, "custom:appId") != appId)
            {
                updateParams["custom:appId"] = appId;
            }

            if (!string.IsNullOrWhiteSpace(gclid) && AWSService.Instance.GetUserAttributeValue(user, "custom:gclid") != gclid)
            {
                updateParams["custom:gclid"] = gclid;
            }

            if (!string.IsNullOrWhiteSpace(fbc) && AWSService.Instance.GetUserAttributeValue(user, "custom:fbc") != fbc)
            {
                updateParams["custom:fbc"] = fbc;
            }

            await AWSService.Instance.UpdateUser(user.Username, updateParams, false);
            return CreateSuccessResponse();
        }
    }
}

