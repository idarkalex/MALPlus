using System;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;

namespace MALPlus.XShared.ViewModels
{
    /// <summary>
    ///     The base class every view model in the app derives from.
    /// </summary>
    /// <remarks>
    ///     This used to be MvvmLight's <c>ViewModelBase</c>. That toolkit has been archived since 2019,
    ///     so the class now sits on top of CommunityToolkit.Mvvm's <see cref="ObservableObject"/> and
    ///     keeps the member names the app was written against: <c>RaisePropertyChanged</c> in its
    ///     parameterless, string and expression forms, plus the inherited <c>SetProperty</c>.
    ///     <para>
    ///     The names are kept on purpose. The app calls <c>RaisePropertyChanged</c> 876 times and
    ///     <c>SetProperty</c> throughout; renaming every call site would turn a dependency swap into a
    ///     rewrite of every view model, with nothing to gain. New code can call
    ///     <see cref="ObservableObject.OnPropertyChanged"/> directly.
    ///     </para>
    /// </remarks>
    public abstract class ViewModelBase : ObservableObject
    {
        /// <summary>
        ///     Raises the change notification for the calling member.
        /// </summary>
        protected void RaisePropertyChanged([CallerMemberName] string propertyName = null)
        {
            OnPropertyChanged(propertyName);
        }

        /// <summary>
        ///     Raises the change notification for the property named by <paramref name="propertyExpression"/>.
        /// </summary>
        /// <remarks>
        ///     MvvmLight took the name out of the expression; CommunityToolkit.Mvvm only takes a string,
        ///     so the expression is read here rather than at 876 call sites.
        /// </remarks>
        protected void RaisePropertyChanged<T>(Expression<Func<T>> propertyExpression)
        {
            if (propertyExpression == null)
                return;

            string name = null;
            if (propertyExpression.Body is MemberExpression member)
                name = member.Member.Name;
            else if (propertyExpression.Body is UnaryExpression { Operand: MemberExpression unary })
                name = unary.Member.Name;

            if (!string.IsNullOrEmpty(name))
                OnPropertyChanged(name);
        }

        /// <summary>
        ///     Raises the change notification for several properties at once.
        /// </summary>
        protected void RaisePropertyChanged(params string[] propertyNames)
        {
            if (propertyNames == null)
                return;

            foreach (var name in propertyNames)
            {
                if (!string.IsNullOrEmpty(name))
                    OnPropertyChanged(name);
            }
        }
    }
}