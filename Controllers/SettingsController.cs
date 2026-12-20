using System.Collections.Generic;
using System.Text.Json;
using System;
using System.Linq;
using System.Threading.Tasks;
using Dorbit.Framework.Contracts.Results;
using Dorbit.Framework.Entities;
using Dorbit.Framework.Extensions;
using Dorbit.Framework.Filters;
using Dorbit.Framework.Services;
using Microsoft.AspNetCore.Mvc;

namespace Dorbit.Framework.Controllers;

[ApiExplorerSettings(GroupName = "framework")]
[Route("Framework/[controller]")]
public class SettingsController(SettingService settingService) : BaseController
{
    [HttpGet, Auth]
    public QueryResult<Dictionary<string, object>> GetAll([FromQuery] List<string> keys)
    {
        return settingService.GetAll(Identity, keys).ToQueryResult();
    }

    [HttpPost, Auth]
    public async Task<CommandResult> SaveAsync([FromBody] Dictionary<string, JsonElement> dict)
    {
        await settingService.SaveAllAsync(Identity, dict);
        return Succeed();
    }
}