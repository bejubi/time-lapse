namespace TimeLapse.Tests.Integration;

using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Xml.Serialization;

public static class DebugUtil
{
    public static void DumpJsonToDebug(this object x, bool isIgnoreNulls = false)
    {
        if (x is string)
        {
            Debug.WriteLine(x);

#if !DEBUG
                Trace.WriteLine(x);
#endif
        }
        else
        {
            var settings = new JsonSerializerSettings { ReferenceLoopHandling = ReferenceLoopHandling.Ignore };
            if (isIgnoreNulls)
            {
                settings.NullValueHandling = NullValueHandling.Ignore;
                settings.ContractResolver = new EmptyCollectionContractResolver();
            }

            Debug.WriteLine(JsonConvert.SerializeObject(x, Formatting.Indented, settings));

#if !DEBUG
                Trace.WriteLine(JsonConvert.SerializeObject(x, Formatting.Indented, settings));
#endif
        }
    }

    public static void DumpJsonToFile(this object document, string path, bool isIgnoreNulls = false)
    {
        if (document is string s)
        {
            var settings = new JsonSerializerSettings { ReferenceLoopHandling = ReferenceLoopHandling.Ignore };
            if (isIgnoreNulls)
            {
                settings.NullValueHandling = NullValueHandling.Ignore;
                settings.ContractResolver = new EmptyCollectionContractResolver();
            }

            var json = JsonConvert.SerializeObject(JsonConvert.DeserializeObject(s), Formatting.Indented, settings);
            File.WriteAllText(path, json);

#if !DEBUG
                Trace.WriteLine(document);
#endif
        }
        else
        {
            var settings = new JsonSerializerSettings { ReferenceLoopHandling = ReferenceLoopHandling.Ignore };
            if (isIgnoreNulls)
            {
                settings.NullValueHandling = NullValueHandling.Ignore;
                settings.ContractResolver = new EmptyCollectionContractResolver();
            }

            var json = JsonConvert.SerializeObject(document, Formatting.Indented, settings);
            File.WriteAllText(path, json);

#if !DEBUG
                Trace.WriteLine(JsonConvert.SerializeObject(document, Formatting.Indented, settings));
#endif
        }
    }

    public static void DumpXmlToDebug(this object document)
    {
        string result;
        var serializer = new XmlSerializer(document.GetType());
        using (var stringWriter = new StringWriter())
        {
            serializer.Serialize(stringWriter, document);
            result = stringWriter.ToString();
        }

        Debug.WriteLine(result);

#if !DEBUG
            Trace.WriteLine(result);
#endif
    }

    public static void DumpXmlToFile(this object document, string path)
    {
        string result;
        var serializer = new XmlSerializer(document.GetType());
        using (var stringWriter = new FileStream(path, FileMode.Create))
        {
            serializer.Serialize(stringWriter, document);
            result = stringWriter.ToString();
        }

        Debug.WriteLine(result);

#if !DEBUG
            Trace.WriteLine(result);
#endif
    }

    private class EmptyCollectionContractResolver : DefaultContractResolver
    {
        protected override JsonProperty CreateProperty(MemberInfo member, MemberSerialization memberSerialization)
        {
            var property = base.CreateProperty(member, memberSerialization);
            var shouldSerialize = property.ShouldSerialize;

            property.ShouldSerialize = obj => (shouldSerialize == null || shouldSerialize(obj)) && !IsEmptyCollection(property, obj);
            return property;
        }

        private static bool IsEmptyCollection(JsonProperty property, object target)
        {
            var value = property.ValueProvider.GetValue(target);
            if (value is ICollection collection && collection.Count == 0)
                return true;

            if (!typeof(IEnumerable).IsAssignableFrom(property.PropertyType))
                return false;

            var countProp = property.PropertyType.GetProperty("Count");
            if (countProp == null)
                return false;

            var count = (int)countProp.GetValue(value, null);
            return count == 0;
        }
    }
}