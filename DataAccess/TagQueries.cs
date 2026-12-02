using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Knowledge_Center_API.DataAccess
{
    public static class TagQueries
    {
        public static readonly string InsertTag = @"
            INSERT INTO ""Tags""
                (""Name"")
            VALUES
                (@Name)
            RETURNING ""TagId"";
        ";

        // Every tag with the number of log entries carrying it (0 for unused tags).
        public static readonly string GetAllTags = @"
            SELECT t.""TagId"", t.""Name"", COUNT(lt.""LogId"") AS ""UsageCount""
            FROM ""Tags"" t
            LEFT JOIN ""LogEntryTags"" lt ON lt.""TagId"" = t.""TagId""
            GROUP BY t.""TagId"", t.""Name""
            ORDER BY t.""Name"";
        ";

        public static readonly string GetTagById = @"
            SELECT * FROM ""Tags""
            WHERE ""TagId"" = @TagId;
        ";

        public static readonly string UpdateTag = @"
            UPDATE ""Tags""
            SET ""Name"" = @Name
            WHERE ""TagId"" = @TagId;
        ";

        public static readonly string DeleteTag = @"
            DELETE FROM ""Tags""
            WHERE ""TagId"" = @TagId;
        ";
    }
}
