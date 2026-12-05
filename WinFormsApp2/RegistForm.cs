using Microsoft.Data.SqlClient;
using WinFormsApp2.Factory;
using WinFormsApp2.Request;

namespace WinFormsApp2
{
    public partial class RegistForm : Form
    {
        private readonly DB _db = new DB();
        private bool _readOnly = false;   // 他の人が編集中で、参照のみで開いた場合 true
        private string? _memberId = null;
        private const string _tableName = "Members";
        private const string _keyColumnName = "MemberId";
        private const int _sqlErrorLockTimeout = 1222;

        public RegistForm()
        {
            InitializeComponent();
            Shown += RegistFormShown;
        }

        // 編集用
        public RegistForm(int memberId) : this()
        {
            _memberId = memberId.ToString();
            Text = "会員編集";
            // コンストラクタ内でDBアクセスをさせない
            // オブジェクトが作れないので例外の扱いが難しい
            // 責務の分離が難しい
        }

        private void RegistFormLoad(object sender, EventArgs e)
        {
            if (_memberId != null)
            {
                LoadMember(_memberId);
            }
        }

        private void RegistFormShown(object sender, EventArgs e)
        {
            if (_memberId == null)
            {
                man_check.Checked = false;
                woman_check.Checked = false;
                name.Focus();
            }
        }

        private void LoadMember(string memberId)
        {
            try
            {
                // 接続とトランザクションを、この画面が閉じるまで保持する
                _db.BeginTransaction();
                try
                {
                    // ロック付きで読み込む(他の人が編集中なら、待たずに1222で失敗する)
                    if (!LoadRow(memberId, true))
                    {
                        _db.Rollback();   // 対象行がなければ、トランザクションを閉じる
                    }
                }
                catch (SqlException ex) when (ex.Number == _sqlErrorLockTimeout)
                {
                    // 他の人が編集中: ロックを諦めて、参照のみで開く
                    _db.Rollback();
                    _readOnly = true;
                    LoadRow(memberId, false);
                    SetReadOnlyMode();
                }
            }
            catch (Exception ex)
            {
                _db.Rollback();   // ロックを残さない

                MessageBox.Show(modCommon.Messages.RegistForm.LoadFailed + "\n" + ex.Message,
                                "エラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
                // これでformの戻り値の設定される
                DialogResult = DialogResult.Cancel;
                Close();
            }
        }

        /// <summary>
        /// 会員情報を読み込んで画面に反映します。
        /// lockRow が true のときは、対象行の更新ロックを取得します(トランザクション中のみ有効)。
        /// 対象行がなければ false を返します。
        /// </summary>
        private bool LoadRow(string memberId, bool lockRow)
        {
            var parameters = new Dictionary<string, object?>();
            parameters.Add($"@{_keyColumnName}", memberId);

            var hint = lockRow ? " WITH (UPDLOCK, ROWLOCK, NOWAIT)" : "";

            var table = _db.Query(
                $"SELECT Name, Age, Gender FROM {_tableName}{hint} WHERE {_keyColumnName} = @{_keyColumnName}",
                parameters);

            if (table.Rows.Count == 0) return false;

            var row = table.Rows[0];
            name.Text = row["Name"].ToString();
            age.Value = Convert.ToDecimal(row["Age"]);
            if (row["Gender"].ToString() == "男性")
            {
                man_check.Checked = true;
            }
            else if (row["Gender"].ToString() == "女性")
            {
                woman_check.Checked = true;
            }
            return true;
        }

        /// <summary>
        /// 参照のみのモードにします。入力欄と保存ボタンを無効にします。
        /// </summary>
        private void SetReadOnlyMode()
        {
            Text = "会員編集(参照のみ)";
            name.Enabled = false;
            age.Enabled = false;
            man_check.Enabled = false;
            woman_check.Enabled = false;
            regist_button.Enabled = false;
        }

        private void SaveButtonClick(object sender, EventArgs e)
        {
            var request = new RequestRegist();
            request.Collect(this);

            var validator = MemberValidatorFactory.Create();

            var result = validator.Validate(request);

            if (!result.IsValid)
            {
                MessageBox.Show(result.ToMessage());
                return;
            }

            if (SaveMember(request))
            {
                Close();
            }
        }

        private bool SaveMember(RequestRegist request)
        {
            // 参照のみで開いている場合は、保存させない(ボタンの無効化に加えた保険)
            if (_readOnly)
            {
                MessageBox.Show(modCommon.Messages.RegistForm.LockFailed, "エラー",
                                MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            try
            {
                string message = string.Empty;

                if (_memberId == null)
                {
                    _db.Insert(_tableName, request, _keyColumnName);
                    message = modCommon.Messages.RegistForm.InsertSuccess;
                }
                else
                {
                    // ロックを持つ接続で更新し、メッセージの前にCOMMITしてロックを解放する
                    _db.Update(_tableName, request, _keyColumnName, _memberId);
                    _db.Commit();
                    message = modCommon.Messages.RegistForm.UpdateSuccess;
                }

                MessageBox.Show(message, "完了",
                                MessageBoxButtons.OK, MessageBoxIcon.Information);
                DialogResult = DialogResult.OK;
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(modCommon.Messages.RegistForm.RegistFailed + "\n" + ex.StackTrace,
                                "エラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _db.Dispose();
            base.OnFormClosed(e);
        }
    }
}
