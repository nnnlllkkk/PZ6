using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using System.Windows.Threading;
using PZ6.Models;
using PZ6.Services;

namespace PZ6.Pages
{
    public partial class Autho : Page
    {
        private const int MaxFailedAttempts = 3;
        private readonly int[] LockoutDurations = { 30, 60, 180 };

        private int failedAttempts = 0;
        private DateTime lockoutEndTime = DateTime.MinValue;
        private DispatcherTimer lockoutTimer;

        public Autho()
        {
            InitializeComponent();
            InitTimer();
            Loaded += Autho_Loaded;
        }

        private void InitTimer()
        {
            lockoutTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            lockoutTimer.Tick += LockoutTimer_Tick;
        }

        private void Autho_Loaded(object sender, RoutedEventArgs e)
        {
            RestorePersistentLockout();

            if (IsCurrentlyLocked())
            {
                ApplyLockoutState();
                UpdateLockoutLabel();
                if (!lockoutTimer.IsEnabled)
                    lockoutTimer.Start();
            }
            else
            {
                UnlockForm(resetCaptcha: failedAttempts == 0);
            }
        }

        private void RestorePersistentLockout()
        {
            if (LockoutState.LockoutEndTime > DateTime.Now)
            {
                lockoutEndTime = LockoutState.LockoutEndTime;
            }
            else if (LockoutState.LockoutEndTime != DateTime.MinValue)
            {
                LockoutState.LockoutEndTime = DateTime.MinValue;
            }
        }

        private bool IsCurrentlyLocked()
        {
            return lockoutEndTime > DateTime.Now;
        }

        private int GetLockoutDurationSeconds()
        {
            int level = LockoutState.LockoutLevel;
            if (level < 0) level = 0;
            if (level >= LockoutDurations.Length) level = LockoutDurations.Length - 1;
            return LockoutDurations[level];
        }

        private void StartLockout()
        {
            int seconds = GetLockoutDurationSeconds();
            lockoutEndTime = DateTime.Now.AddSeconds(seconds);

            int nextLevel = LockoutState.LockoutLevel + 1;
            if (nextLevel >= LockoutDurations.Length)
                nextLevel = LockoutDurations.Length - 1;

            LockoutState.LockoutLevel = nextLevel;
            LockoutState.LockoutEndTime = lockoutEndTime;

            ApplyLockoutState();
            UpdateLockoutLabel();

            if (!lockoutTimer.IsEnabled)
                lockoutTimer.Start();
        }

        private void LockoutTimer_Tick(object sender, EventArgs e)
        {
            if (!IsCurrentlyLocked())
            {
                UnlockForm(resetCaptcha: true);
                return;
            }

            UpdateLockoutLabel();
        }

        private void UpdateLockoutLabel()
        {
            TimeSpan remaining = lockoutEndTime - DateTime.Now;
            int secondsLeft = (int)Math.Ceiling(remaining.TotalSeconds);
            if (secondsLeft < 0) secondsLeft = 0;

            tblLockoutTimer.Visibility = Visibility.Visible;
            tblLockoutTimer.Text = $"Превышено число попыток. Повторный ввод доступен через: {secondsLeft} сек.";
        }

        private void ApplyLockoutState()
        {
            tbLogin.IsEnabled = false;
            pbPassword.IsEnabled = false;
            tbPasswordVisible.IsEnabled = false;
            chkShowPassword.IsEnabled = false;
            tbCaptcha.IsEnabled = false;
            btnRefreshCaptcha.IsEnabled = false;
            btnEnter.IsEnabled = false;
        }

        private void UnlockForm(bool resetCaptcha)
        {
            lockoutTimer.Stop();
            lockoutEndTime = DateTime.MinValue;
            LockoutState.LockoutEndTime = DateTime.MinValue;

            tblLockoutTimer.Visibility = Visibility.Collapsed;
            tblLockoutTimer.Text = string.Empty;

            tbLogin.IsEnabled = true;
            pbPassword.IsEnabled = true;
            tbPasswordVisible.IsEnabled = true;
            chkShowPassword.IsEnabled = true;
            tbCaptcha.IsEnabled = true;
            btnRefreshCaptcha.IsEnabled = true;
            btnEnter.IsEnabled = true;

            failedAttempts = 0;
            tblAttemptsWarning.Visibility = Visibility.Collapsed;
            tblAttemptsWarning.Text = string.Empty;

            if (resetCaptcha)
            {
                tblCaptcha.Visibility = Visibility.Collapsed;
                pnlCaptcha.Visibility = Visibility.Collapsed;
                tblCaptcha.Text = string.Empty;
                tbCaptcha.Clear();
            }
        }

        private string GetCurrentPassword()
        {
            return chkShowPassword.IsChecked == true
                ? tbPasswordVisible.Text.Trim()
                : pbPassword.Password.Trim();
        }

        private void ClearPasswordInputs()
        {
            pbPassword.Clear();
            tbPasswordVisible.Clear();
        }

        private void chkShowPassword_Checked(object sender, RoutedEventArgs e)
        {
            tbPasswordVisible.Text = pbPassword.Password;
            pbPassword.Visibility = Visibility.Collapsed;
            tbPasswordVisible.Visibility = Visibility.Visible;
        }

        private void chkShowPassword_Unchecked(object sender, RoutedEventArgs e)
        {
            pbPassword.Password = tbPasswordVisible.Text;
            tbPasswordVisible.Visibility = Visibility.Collapsed;
            pbPassword.Visibility = Visibility.Visible;
        }

        private void GenerateCaptcha()
        {
            tblCaptcha.Visibility = Visibility.Visible;
            pnlCaptcha.Visibility = Visibility.Visible;
            tblCaptcha.Text = CaptchaGenerator.GenerateCaptchaText(6);
            tblCaptcha.TextDecorations = TextDecorations.Strikethrough;
            tbCaptcha.Clear();
        }

        private void btnRefreshCaptcha_Click(object sender, RoutedEventArgs e)
        {
            if (!IsCurrentlyLocked())
                GenerateCaptcha();
        }

        private void LogLoginAttempt(LeasingDBEntities db, string login, bool isSuccess, string failReason)
        {
            var entry = new LoginHistory
            {
                UserLogin = string.IsNullOrWhiteSpace(login) ? "(пусто)" : login,
                AttemptTime = DateTime.Now,
                IsSuccess = isSuccess,
                FailReason = failReason
            };
            db.LoginHistory.Add(entry);
            db.SaveChanges();
        }

        private void btnEnter_Click(object sender, RoutedEventArgs e)
        {
            if (IsCurrentlyLocked())
            {
                ApplyLockoutState();
                UpdateLockoutLabel();
                return;
            }

            string login = tbLogin.Text.Trim();
            string passwordHash = Hash.HashPassword(GetCurrentPassword());

            using (var db = new LeasingDBEntities())
            {
                var user = db.Users.FirstOrDefault(u => u.Login == login && u.PasswordHash == passwordHash);
                string roleName = user?.Roles?.RoleName ?? string.Empty;

                bool captchaRequired = failedAttempts >= 1;
                bool captchaValid = !captchaRequired ||
                                    string.Equals(tbCaptcha.Text.Trim(), tblCaptcha.Text.Trim(), StringComparison.OrdinalIgnoreCase);

                if (user != null && captchaValid)
                {
                    LogLoginAttempt(db, login, true, null);

                    LockoutState.LockoutLevel = 0;
                    LockoutState.LockoutEndTime = DateTime.MinValue;

                    MessageBox.Show("Вы вошли под: " + roleName);
                    LoadPage(roleName, user);
                    return;
                }

                string reason;
                if (user == null && captchaRequired && !captchaValid)
                    reason = "Неверный логин/пароль и неверная CAPTCHA";
                else if (user == null)
                    reason = "Неверный логин или пароль";
                else
                    reason = "Неверная CAPTCHA";

                LogLoginAttempt(db, login, false, reason);

                failedAttempts += 1;
                ClearPasswordInputs();

                if (failedAttempts >= MaxFailedAttempts)
                {
                    tblAttemptsWarning.Visibility = Visibility.Collapsed;
                    MessageBox.Show("Превышено число попыток входа. Ввод временно заблокирован.");
                    StartLockout();
                }
                else
                {
                    int attemptsLeft = MaxFailedAttempts - failedAttempts;
                    GenerateCaptcha();
                    tblAttemptsWarning.Visibility = Visibility.Visible;
                    tblAttemptsWarning.Text = $"Осталось попыток: {attemptsLeft}";
                    MessageBox.Show($"{reason}. Осталось попыток: {attemptsLeft}");
                }
            }
        }

        private void btnEnterGuest_Click(object sender, RoutedEventArgs e)
        {
            NavigationService.Navigate(new Client(null, "Гость"));
        }

        private void LoadPage(string role, Users user)
        {
            UnlockForm(resetCaptcha: true);
            tbLogin.Clear();
            NavigationService.Navigate(new Client(user, role));
        }
    }
}
