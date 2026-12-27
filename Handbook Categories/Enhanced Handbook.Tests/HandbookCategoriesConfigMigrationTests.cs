using System;
using System.Collections;
using System.Reflection;
using Enhanced_Handbook;
using Newtonsoft.Json;
using Xunit;

namespace Enhanced_Handbook.Tests;

public sealed class HandbookCategoriesConfigMigrationTests
{
    private static readonly Type ConfigType = typeof(Handbook_CategoriesModSystem).Assembly.GetType(
        "Enhanced_Handbook.HandbookCategoriesConfig",
        throwOnError: true)!;

    [Fact]
    public void DeserializeLegacyPre180ConfigKeepsSortedCategoriesAndAppliesNewDefaults()
    {
        const string json = """
        {
          "onlyGridPages": false,
          "disableTutorialTab": false,
          "disableBlocksAndItemsTab": false,
          "disableGuidesTab": false,
          "disableOriginalSearchButton": true,
          "disableDragAndDrop": false,
          "usesEnglishDefaults": false,
          "categories": [
            {
              "name": "Bookmarks",
              "matchWords": [],
              "matchTitleWords": [],
              "forbiddenWords": [],
              "forbiddenTitleWords": [],
              "tabBackgroundColor": "default"
            },
            {
              "name": "Stuff",
              "matchWords": ["tool"],
              "matchTitleWords": [],
              "forbiddenWords": ["=item-armorstand", "=item-dough-rice"],
              "forbiddenTitleWords": [],
              "tabBackgroundColor": "default"
            }
          ]
        }
        """;

        object config = JsonConvert.DeserializeObject(json, ConfigType)!;

        Assert.True(GetBool(config, "EnableGroupCreationHotkeys"));
        Assert.True(GetBool(config, "HasSeenSetupMessage"));
        Assert.False(GetBool(config, "CreateVariantCategories"));
        Assert.True(GetBool(config, "CreateEverythingGrouped"));
        Assert.True(GetInternalBool(config, "NeedsSaveAfterMigration"));

        IList categories = GetList(config, "Categories");
        Assert.Equal(2, categories.Count);
        Assert.Equal("Bookmarks", GetString(categories[0]!, "Name"));
        Assert.Equal("Stuff", GetString(categories[1]!, "Name"));
        Assert.Equal(new[] { "=item-armorstand", "=item-dough-rice" }, GetStringList(categories[1]!, "ForbiddenWords"));
    }

    [Fact]
    public void DeserializeModernConfigPreservesExplicitNewSettings()
    {
        const string json = """
        {
          "enableGroupCreationHotkeys": false,
          "hasSeenSetupMessage": false,
          "createVariantCategories": true,
          "createEverythingGrouped": false,
          "categories": []
        }
        """;

        object config = JsonConvert.DeserializeObject(json, ConfigType)!;

        Assert.False(GetBool(config, "EnableGroupCreationHotkeys"));
        Assert.False(GetBool(config, "HasSeenSetupMessage"));
        Assert.True(GetBool(config, "CreateVariantCategories"));
        Assert.False(GetBool(config, "CreateEverythingGrouped"));
    }

    private static bool GetBool(object instance, string propertyName)
    {
        return (bool)GetProperty(instance, propertyName).GetValue(instance)!;
    }

    private static bool GetInternalBool(object instance, string propertyName)
    {
        return (bool)instance.GetType()
            .GetProperty(propertyName, BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(instance)!;
    }

    private static string GetString(object instance, string propertyName)
    {
        return (string)GetProperty(instance, propertyName).GetValue(instance)!;
    }

    private static IList GetList(object instance, string propertyName)
    {
        return (IList)GetProperty(instance, propertyName).GetValue(instance)!;
    }

    private static string[] GetStringList(object instance, string propertyName)
    {
        IList list = GetList(instance, propertyName);
        string[] values = new string[list.Count];

        for (int i = 0; i < list.Count; i++)
        {
            values[i] = (string)list[i]!;
        }

        return values;
    }

    private static PropertyInfo GetProperty(object instance, string propertyName)
    {
        return instance.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public)!;
    }
}
