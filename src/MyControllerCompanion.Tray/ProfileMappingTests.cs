using System.Collections.Generic;
using MyControllerCompanion.Core;

namespace MyControllerCompanion.Tray
{
    internal static class ProfileMappingTests
    {
        public static string Run()
        {
            var desktop = new Profile { Name = "桌面", MatchMode = "Desktop", Map = new Mapping { A = "J" } };
            var independent = new Profile { Name = "独立", Map = new Mapping { A = "K" } };
            var follower = new Profile { Name = "跟随者", MappingSource = "独立", Map = new Mapping { A = "L" } };
            var followerOfFollower = new Profile { Name = "非法链", MappingSource = "跟随者", Map = new Mapping { A = "M" } };
            var profiles = new List<Profile> { desktop, independent, follower, followerOfFollower };

            if (ProfileMapping.EffectiveMap(follower, profiles).A != "K") return "follower does not resolve independent source";
            independent.Map.A = "N";
            if (ProfileMapping.EffectiveMap(follower, profiles).A != "N") return "follower did not see live source change";
            if (ProfileMapping.EffectiveMap(followerOfFollower, profiles).A != "M") return "mapping source chain was not rejected";
            var selfLinked = new Profile { Name = "自环", MappingSource = "自环", Map = new Mapping { A = "Q" } };
            profiles.Add(selfLinked);
            if (ProfileMapping.EffectiveMap(selfLinked, profiles).A != "Q") return "self source was not rejected";
            follower.MappingSource = "缺失";
            if (ProfileMapping.EffectiveMap(follower, profiles).A != "L") return "missing source did not fall back to own map";
            return "PASS";
        }
    }
}
