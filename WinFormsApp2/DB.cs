using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace WinFormsApp2
{
    public class DB : IDisposable
    {
        private readonly string _connStr;
        private SqlConnection? _conn;   // トランザクション中だけ保持
        private SqlTransaction? _tx;

        public DB()
        {
            var config = new ConfigurationBuilder()
                .SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile("appsettings.json", optional: false)
                .Build();

            _connStr = config.GetConnectionString("Members")
                       ?? throw new InvalidOperationException(string.Format(modCommon.Messages.DBError.CannotOpenFile, "Members"));
        }

        public void BeginTransaction()
        {
            if (_tx != null)
            {
                throw new InvalidOperationException("トランザクションは既に開始されています。");
            }

            var conn = new SqlConnection(_connStr);
            try
            {
                conn.Open();
                _tx = conn.BeginTransaction();
                _conn = conn;
            }
            catch
            {
                conn.Dispose();
                throw;
            }
        }

        public void Commit()
        {
            try { _tx?.Commit(); }
            finally { CloseTransaction(); }
        }

        public void Rollback()
        {
            try { _tx?.Rollback(); }
            finally { CloseTransaction(); }
        }

        private void CloseTransaction()
        {
            _tx?.Dispose(); _tx = null;
            _conn?.Dispose(); _conn = null;
        }

        public void Dispose()
        {
            // 未完了ならロールバックして、ロックを確実に解放する
            Rollback();
        }

        public DataTable Query(string sql, Dictionary<string, object?> parameters)
        {
            // トランザクション中は、保持している接続とトランザクションを使う
            if (_tx != null)
            {
                return QueryCore(_conn!, _tx, sql, parameters);
            }

            using var conn = new SqlConnection(_connStr);
            return QueryCore(conn, null, sql, parameters);
        }

        private static DataTable QueryCore(SqlConnection conn, SqlTransaction? tx, string sql, Dictionary<string, object?> parameters)
        {
            using var cmd = new SqlCommand(sql, conn, tx);   // tx を渡すのが重要
            foreach (var p in parameters)
            {
                cmd.Parameters.AddWithValue(p.Key, p.Value ?? DBNull.Value);
            }

            var table = new DataTable();
            using var adapter = new SqlDataAdapter(cmd);
            adapter.Fill(table);
            return table;
        }

        public int Execute(string sql, Dictionary<string, object?> parameters)
        {
            if (_tx != null)
            {
                return ExecuteCore(_conn!, _tx, sql, parameters);
            }

            using var conn = new SqlConnection(_connStr);
            conn.Open();
            return ExecuteCore(conn, null, sql, parameters);
        }

        private static int ExecuteCore(SqlConnection conn, SqlTransaction? tx, string sql, Dictionary<string, object?> parameters)
        {
            using var cmd = new SqlCommand(sql, conn, tx);   // tx を渡すのが重要
            foreach (var p in parameters)
            {
                cmd.Parameters.AddWithValue(p.Key, p.Value ?? DBNull.Value);
            }
            return cmd.ExecuteNonQuery();
        }

        /// <summary>
        /// values の Key をカラム名として INSERT を実行します。
        /// idColumn(自動採番列など)は除外します。
        /// </summary>
        public int Insert(string tableName, Dictionary<string, object?> values, string idColumn = "Id")
        {
            var columns = new List<string>();
            var placeholders = new List<string>();
            var parameters = new Dictionary<string, object?>();

            foreach (var item in values)
            {
                if (string.Equals(item.Key, idColumn, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                columns.Add(QuoteIdentifier(item.Key));
                placeholders.Add("@" + item.Key);
                parameters["@" + item.Key] = item.Value;
            }

            if (columns.Count == 0)
            {
                throw new ArgumentException(modCommon.Messages.DBError.NotExistInsertColumn, nameof(values));
            }

            string sql = string.Format(
                "INSERT INTO {0} ({1}) VALUES ({2})",
                QuoteIdentifier(tableName),
                string.Join(", ", columns),
                string.Join(", ", placeholders));

            return Execute(sql, parameters);
        }

        /// <summary>
        /// values の Key をカラム名として UPDATE を実行します。
        /// idColumn は SET に含めず、WHERE 条件にのみ使用します。
        /// </summary>
        public int Update(string tableName, Dictionary<string, object?> values,
                          string idColumn, object idValue)
        {
            var sets = new List<string>();
            var parameters = new Dictionary<string, object?>();

            foreach (var item in values)
            {
                if (string.Equals(item.Key, idColumn, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                sets.Add(string.Format("{0} = @{1}", QuoteIdentifier(item.Key), item.Key));
                parameters["@" + item.Key] = item.Value;
            }

            if (sets.Count == 0)
            {
                throw new ArgumentException(modCommon.Messages.DBError.NotExistUpdateColumn, nameof(values));
            }

            // WHERE 句用のパラメータを追加
            parameters["@" + idColumn] = idValue;

            string sql = string.Format(
                "UPDATE {0} SET {1} WHERE {2} = @{3}",
                QuoteIdentifier(tableName),
                string.Join(", ", sets),
                QuoteIdentifier(idColumn),
                idColumn);

            return Execute(sql, parameters);
        }

        // DB クラス
        public int DeleteByIds(string tableName, string idColumn, IReadOnlyList<int> ids)
        {
            if (ids.Count == 0)
            {
                return 0;
            }

            var parameters = new Dictionary<string, object?>();
            var paramNames = new List<string>();

            for (int i = 0; i < ids.Count; i++)
            {
                string paramName = "@id" + i;
                paramNames.Add(paramName);
                parameters[paramName] = ids[i];
            }

            string sql = string.Format(
                "DELETE FROM {0} WHERE {1} IN ({2})",
                QuoteIdentifier(tableName),
                QuoteIdentifier(idColumn),
                string.Join(", ", paramNames));

            return Execute(sql, parameters);
        }

        /// <summary>
        /// テーブル名・列名を [ ] で囲み、SQLインジェクションを防ぎます。
        /// </summary>
        private static string QuoteIdentifier(string name)
        {
            return "[" + name.Replace("]", "]]") + "]";
        }
    }
}
