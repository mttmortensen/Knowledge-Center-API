using Knowledge_Center_API.DataAccess;
using Knowledge_Center_API.Services.Validation;
using Npgsql;
using NpgsqlTypes;
using Knowledge_Center_API.Models.TagEntries;


namespace Knowledge_Center_API.Services.Core
{
    public class TagService
    {
        private readonly Database _db;
        public TagService(Database db)
        {
            _db = db;
        }

        /* ===================== CRUD ===================== */

        // Create
        public bool CreateTag(Tags tag)
        {
            // Validate Input Fields
            FieldValidator.ValidateRequiredString(tag.Name, "Tag Name", 100);

            //Build SQL Parameters
            List<NpgsqlParameter> tagParameters = new List<NpgsqlParameter>
            {
                new NpgsqlParameter("@Name", NpgsqlDbType.Varchar, 100) { Value = tag.Name }
            };

            // Run the INSERT Query and capture the DB-generated id
            int newTagId = _db.ExecuteScalar<int>(TagQueries.InsertTag, tagParameters);
            if (newTagId <= 0)
                return false;

            tag.TagId = newTagId;
            return true;
        }

        // Read
        public List<TagListItem> GetAllTags()
        {
            // Every tag with how many log entries carry it
            var rawDBResults = _db.ExecuteQuery(TagQueries.GetAllTags, null);

            return rawDBResults.Select(rawDBRow => new TagListItem
            {
                TagId = Convert.ToInt32(rawDBRow["TagId"]),
                Name = rawDBRow["Name"].ToString(),
                UsageCount = Convert.ToInt32(rawDBRow["UsageCount"])
            }).ToList();
        }

        public Tags GetTagById(int tagId)
        {
            // Validate Input Fields
            FieldValidator.ValidateId(tagId, "Tag ID");

            // Build SQL Parameters
            List<NpgsqlParameter> tagParameters = new List<NpgsqlParameter>
            {
                new NpgsqlParameter("@TagId", NpgsqlDbType.Integer) { Value = tagId }
            };

            // Execute the SELECT query to get a specific tag by ID
            var rawDBResults = _db.ExecuteQuery(TagQueries.GetTagById, tagParameters);

            // If no results, return null
            if (rawDBResults.Count == 0) return null;

            // Map the first row to a Tags object
            return ConvertDBRowToClassObj(rawDBResults[0]);
        }

        // Update
        public bool UpdateTag(Tags tag)
        {
            // Validate Input Fields
            FieldValidator.ValidateId(tag.TagId, "Tag ID");
            FieldValidator.ValidateRequiredString(tag.Name, "Tag Name", 100);

            // Build SQL Parameters
            List<NpgsqlParameter> tagParameters = new List<NpgsqlParameter>
            {
                new NpgsqlParameter("@TagId", NpgsqlDbType.Integer) { Value = tag.TagId },
                new NpgsqlParameter("@Name", NpgsqlDbType.Varchar, 100) { Value = tag.Name }
            };

            // Run the UPDATE Query
            int result = _db.ExecuteNonQuery(TagQueries.UpdateTag, tagParameters);

            // Return true to see if UPDATE was successful
            return result > 0;
        }

        // Delete
        public bool DeleteTag(int tagId)
        {
            // Validate Input Fields
            FieldValidator.ValidateId(tagId, "Tag ID");

            // Build SQL Parameters
            List<NpgsqlParameter> tagParameters = new List<NpgsqlParameter>
            {
                new NpgsqlParameter("@TagId", NpgsqlDbType.Integer) { Value = tagId }
            };

            // Run the DELETE Query
            int result = _db.ExecuteNonQuery(TagQueries.DeleteTag, tagParameters);

            // Return true to see if DELETE was successful
            return result > 0;
        }

        /* ===================== DATA TYPE CONVERTERS (MAPPERS) ===================== */

        private Tags ConvertDBRowToClassObj(Dictionary<string, object> rawDBRow)
        {
            return new Tags
            {
                TagId = Convert.ToInt32(rawDBRow["TagId"]),
                Name = rawDBRow["Name"].ToString()
            };
        }

    }
}
